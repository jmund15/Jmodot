namespace Jmodot.Implementation.AI.HSM;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Implementation.AI.BB;
using Implementation.Combat;
using Implementation.Combat.Status;
using Implementation.Visual.Effects;
using Jmodot.Core.Actors;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Combat;
using Jmodot.Implementation.Movement.Strategies;
using Jmodot.Core.Visual.Animation.Sprite;
using Shared;
using GColl = Godot.Collections;

/// <summary>
/// Generic HSM state that an entity enters when any behavior-altering status
/// (freeze, stun, root, etc.) is active on its
/// <see cref="StatusEffectComponent"/>. Resolves which trigger tag is currently
/// active, looks up the corresponding <see cref="BehaviorAlterationProfile"/> in
/// <see cref="ProfileMap"/>, and applies its movement/visual/animation overrides
/// while the state is active.
/// </summary>
/// <remarks>
/// <para>
/// A new behavior-altering status is one row in <see cref="SharedDefaults"/>. That set starts the state (through
/// <see cref="Implementation.AI.HSM.TransitionConditions.StatusActiveAnyTagCondition"/>), gives it a profile and ends it.
/// </para>
/// <para>
/// For unique mechanics (button-mash escape, intensity scaling), subclass
/// <see cref="BehaviorAlterationProfile"/> instead of subclassing this state —
/// that keeps "what does the entity do?" in one generic dispatcher and "how
/// does this status uniquely behave?" in the polymorphic Profile family.
/// </para>
/// <para>
/// The profile is picked again when the active statuses change while the state runs.
/// </para>
/// <para>
/// The state ends itself once none of its statuses is active, and goes to the start state of its compound. It asks
/// after every rule and transition, so a death on the thaw tick still wins.
/// </para>
/// <para>
/// <see cref="BBDataSig.BehaviorSuppressed"/> is true exactly while this state runs, so a check can refuse a move
/// during it without refusing one while the status waits for a guard.
/// </para>
/// </remarks>
[GlobalClass, Tool]
public partial class BehaviorSuppressedState : State, IAnimatedState
{
    /// <summary>
    /// The suppression profile's animation override, so the animation authority reads this state as
    /// a claimant while it is suppressing with a clip and as silent otherwise — a profile with no
    /// override leaves the entity's fallback tier, where present, correctly in charge.
    /// </summary>
    public StringName? AnimationName => this._activeProfile?.AnimationOverride;

    /// <inheritdoc />
    public bool IsAnimated => this.AnimationName is { IsEmpty: false };

    /// <summary>
    /// This state performs its own clip in <c>OnEnter</c> for frame-exactness, so it carries a live
    /// performance handle. Arbitration never reads it.
    /// </summary>
    public IAnimationOrchestrator? AnimationOrchestrator => this._animationOrchestrator;

    /// <summary>
    /// Per-trigger-tag profile. The state finds the first key whose tag is currently
    /// active on the StatusEffectComponent and uses its mapped profile. If no key
    /// matches but a tag IS active (legitimate gap), falls back to <see cref="DefaultProfile"/>.
    /// </summary>
    /// <remarks>
    /// Iteration order is dictionary-insertion order — for entities where multiple trigger
    /// tags can be simultaneously active (rare; e.g., freeze+stun stacked), first-inserted
    /// wins. Author profile maps with non-overlapping tag sets, or accept first-insertion-wins.
    /// </remarks>
    [Export] public GColl.Dictionary<CombatTag, BehaviorAlterationProfile> ProfileMap { get; set; } = new();

    /// <summary>
    /// Fallback profile used when ProfileMap doesn't contain an entry for the active
    /// trigger tag. Lets entities define a generic "any unmapped behavior-alter
    /// looks like X" without enumerating every tag.
    /// </summary>
    [Export] public BehaviorAlterationProfile? DefaultProfile { get; set; }

    /// <summary>
    /// Shared, project-authored tag→profile defaults. Consulted only when the active
    /// trigger tag has NO entry in this entity's own <see cref="ProfileMap"/>, so a new
    /// suppressing status can be added for every entity at once via a single data edit
    /// on the shared set rather than a per-entity ProfileMap entry.
    /// </summary>
    [Export] public SuppressionProfileSet? SharedDefaults { get; set; }

    private BehaviorAlterationProfile? _activeProfile;
    private VisualEffectController? _visualController;
    private bool _visualPlayed;
    private IAnimationOrchestrator? _animationOrchestrator;
    private bool _animationStarted;

    /// <summary>The body moves as the active status's profile says.</summary>
    protected override bool OffersMovementOverride => false;

    protected override void OnInit()
    {
        base.OnInit();
        BB.Set(BBDataSig.BehaviorSuppressed, false);
    }

    protected override BaseMovementStrategy3D? PickMovementStrategy()
    {
        _activeProfile = ResolveActiveProfile();
        // A body that nothing moves has no movement to override.
        return BB.TryGet<IMovementProcessor3D>(BBDataSig.MovementProcessor, out var processor) && processor != null
            ? _activeProfile?.MovementStrategyOverride
            : null;
    }

    protected override void OnEnter()
    {
        base.OnEnter();
        BB.Set(BBDataSig.BehaviorSuppressed, true);
        BeginProfile();
    }

    protected override void OnProcessPhysics(float delta)
    {
        base.OnProcessPhysics(delta);
        PickProfileAgain();
        _activeProfile?.OnSuppressionProcess(this, delta);
    }

    protected override void OnExit()
    {
        BB.Set(BBDataSig.BehaviorSuppressed, false);
        EndProfile();
        base.OnExit();
    }

    protected override void CheckFinished()
    {
        if (!IsSuppressed()) { Finish(); }
    }

    private bool IsSuppressed()
        => BB.TryGet<StatusEffectComponent>(BBDataSig.StatusEffects, out var statuses) && statuses != null
           && (SharedDefaults?.IsAnyActive(statuses) == true || ProfileMap.Keys.Any(tag => tag != null && statuses.HasTag(tag)));

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (SharedDefaults == null)
        {
            warnings.Add("Shared Defaults is empty, so no shared status starts, shapes or ends this state. Assign the project's suppression profile set.");
        }
        else
        {
            warnings.AddRange(ProfileMap.Keys.Where(tag => tag != null && !SharedDefaults.Defaults.ContainsKey(tag))
                .Select(tag => $"Profile Map lists the status '{tag.CategoryName}', which Shared Defaults lacks, so that status never starts this state. Add it to the shared set."));
        }
        return warnings.Concat(base._GetConfigurationWarnings()).ToArray();
    }

    // Once nothing suppresses, the state is about to end, and it keeps its last profile until it does.
    private void PickProfileAgain()
    {
        if (!IsSuppressed() || ResolveActiveProfile() == _activeProfile) { return; }

        EndProfile();
        ReclaimMovement();
        BeginProfile();
    }

    private void BeginProfile()
    {
        if (_activeProfile == null) { return; }

        ApplyDefaults(_activeProfile);
        _activeProfile.OnSuppressionEnter(this);
    }

    private void EndProfile()
    {
        if (_activeProfile == null) { return; }

        var profile = _activeProfile;
        _activeProfile = null;
        try
        {
            profile.OnSuppressionExit(this);
        }
        catch (System.Exception ex)
        {
            JmoLogger.Error(this, $"Profile OnSuppressionExit threw: {ex.Message}");
        }
        RestoreDefaults(profile);
    }

    private BehaviorAlterationProfile? ResolveActiveProfile()
    {
        if (!BB.TryGet<StatusEffectComponent>(BBDataSig.StatusEffects, out var statusComp) || statusComp == null)
        {
            return null;
        }

        foreach (var kvp in ProfileMap)
        {
            if (kvp.Key != null && statusComp.HasTag(kvp.Key))
            {
                // Per-entity author intent wins first — including an explicit null value,
                // which deliberately resolves to DefaultProfile, NOT the shared set.
                return kvp.Value ?? DefaultProfile;
            }
        }

        // No per-entity ProfileMap entry for the active tag — consult the shared
        // tag→profile defaults so a new suppressing status is one edit on the shared
        // set instead of a per-entity ProfileMap addition on every entity.
        if (SharedDefaults?.Defaults != null)
        {
            foreach (var kvp in SharedDefaults.Defaults)
            {
                if (kvp.Key != null && statusComp.HasTag(kvp.Key))
                {
                    return kvp.Value ?? DefaultProfile;
                }
            }
        }

        // No mapped tag is active. Only fall back to default if ANY tag is
        // active (we wouldn't have entered this state otherwise) — but since
        // unit tests can call Enter directly, just return DefaultProfile when
        // no map entry matches. The transition framework guards entry timing.
        return DefaultProfile;
    }

    private void ApplyDefaults(BehaviorAlterationProfile profile)
    {
        if (profile.PersistentVisualEffect != null)
        {
            _visualController = ResolveVisualController();
            if (_visualController != null)
            {
                _visualController.PlayEffect(profile.PersistentVisualEffect);
                _visualPlayed = true;
            }
        }

        if (profile.AnimationOverride != null && !profile.AnimationOverride.IsEmpty)
        {
            if (BB.TryGet<IAnimationOrchestrator>(BBDataSig.AnimationOrchestrator, out _animationOrchestrator)
                && _animationOrchestrator != null)
            {
                _animationOrchestrator.StartAnim(profile.AnimationOverride);
                _animationStarted = true;
            }
        }
    }

    private void RestoreDefaults(BehaviorAlterationProfile profile)
    {
        if (_visualPlayed && profile.PersistentVisualEffect != null && _visualController != null
            && GodotObject.IsInstanceValid(_visualController))
        {
            _visualController.StopEffect(profile.PersistentVisualEffect);
        }

        _visualPlayed = false;
        _visualController = null;

        if (_animationStarted && _animationOrchestrator != null)
        {
            _animationOrchestrator.StopAnim();
        }

        _animationStarted = false;
        _animationOrchestrator = null;
    }

    private VisualEffectController? ResolveVisualController()
    {
        if (BB.TryGet<VisualEffectController>(BBDataSig.VisualEffectController, out var vec))
        {
            return vec;
        }
        return null;
    }
}
