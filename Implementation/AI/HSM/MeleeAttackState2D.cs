namespace Jmodot.Implementation.AI.HSM;

using System.Collections.Generic;
using System.Linq;
using Actors;
using BB;
using Core.Actors;
using Combat;
using Core.Input;
using Core.Stats;
using Core.Visual.Animation.Sprite;
using Shared;
using Shared.GodotExceptions;
using Visual.Animation.Sprite;
using GCol = Godot.Collections;

/// <summary>
/// A 2D melee attack, or a combo of them. Each swing turns to the stick as it starts, holds still, plays its clip so the
/// blow frame comes up as the hitbox opens, and hits what that area touches.
/// </summary>
/// <remarks>
/// Needs a <see cref="HitboxComponent2D"/> with a CollisionShape2D child, which the running swing shapes and places;
/// leaving puts the shape back. The move input does not steer the body here, so give the state a
/// <see cref="State.MovementStrategyOverride2D"/> with friction for a <see cref="MeleeAttack2D.Lunge"/> to slide. A
/// subclass that overrides <c>OnInit</c>, <c>OnEnter</c>, <c>OnExit</c>, <c>OnProcessPhysics</c> or
/// <c>CheckFinished</c> calls the base.
/// </remarks>
[GlobalClass, Tool]
public partial class MeleeAttackState2D : State, IAnimatedState
{
    // Float steps of 1/60 add up to a hair under a whole number of ticks.
    private const double Slack = 0.0001;

    /// <summary>The swings of this attack, played in this order. One swing is a plain attack.</summary>
    [ExportGroup("Attacks")]
    [Export] public GCol.Array<MeleeAttack2D> Combo { get; private set; } = new();

    /// <summary>On: after the last swing the next one is the first again. Off: the last swing ends the attack.</summary>
    [Export] public bool Loops { get; private set; }

    /// <summary>
    /// The input that asks for the next swing, pressed again in time. Empty plays every swing in turn with no press.
    /// </summary>
    [Export] public InputAction? AttackAction { get; private set; }

    /// <summary>
    /// On: once a swing is over, holding the move input ends the attack at once, so the body walks off instead of waiting
    /// out the Chain Window. A press already made for the next swing still chains. Needs a MovementComponent2D.
    /// </summary>
    [Export] public bool StickEndsChainWait { get; private set; }

    /// <summary>The state to go to once the attack is over. Empty goes to the start state around this one.</summary>
    [ExportGroup("Leaving")]
    [Export(PropertyHint.NodeType, "State")] public State? OnEndGoTo { get; private set; }

    /// <summary>The state to go to as soon as a swing hits something. Empty carries on with the attack.</summary>
    [Export(PropertyHint.NodeType, "State")] public State? OnHitGoTo { get; private set; }

    private HitboxComponent2D _hitbox = null!;
    private CollisionShape2D _hitShape = null!;
    private IAnimationOrchestrator? _orchestrator;
    private MovementComponent2D? _mover;
    private FacingComponent2D? _facing;
    private IStatProvider? _stats;
    private IIntentSource? _intent;
    private StringName _claim = null!;
    private Shape2D? _authoredShape;
    private Transform2D _authoredPlace;
    private IReadOnlyList<MeleeAttack2D> _attacks = null!;
    private MeleeAttack2D? _swing;
    private int _index;
    private double _elapsed;
    private double _endsAt;
    private bool _opened;
    private bool _queued;
    private bool _hit;
    private Vector2? _carriedAt;
    private Vector2? _shove;

    public bool IsAnimated => Attacks.Count > 0;

    public StringName? AnimationName => (_swing ?? Attacks.FirstOrDefault())?.Clip;

    public IAnimationOrchestrator? AnimationOrchestrator => _orchestrator;

    /// <summary>The swings to play, read as the state is entered. A subclass picks its own list here.</summary>
    protected virtual IReadOnlyList<MeleeAttack2D> Attacks => Combo;

    /// <summary>
    /// What the scene dock says when <see cref="Attacks"/> is empty. A subclass whose list is only known in play returns
    /// null.
    /// </summary>
    protected virtual string? NoAttacksWarning => "Combo is empty, so there is nothing to attack with.";

    protected override void OnInit()
    {
        base.OnInit();
        if (!BB.TryGet(BBDataSig.HitboxComponent, out HitboxComponent2D? hitbox) || hitbox == null)
        {
            throw new NodeConfigurationException($"'{Name}' attacks, but this entity has no HitboxComponent2D.", this);
        }
        if (!hitbox.TryGetFirstChildOfType<CollisionShape2D>(out var shape) || shape == null)
        {
            throw new NodeConfigurationException($"'{Name}' needs a CollisionShape2D under '{hitbox.Name}'.", this);
        }

        foreach (var swing in Combo) { swing?.ValidateRequiredExports(); }

        _hitbox = hitbox;
        _hitShape = shape;
        BB.TryGet(BBDataSig.AnimationOrchestrator, out _orchestrator);
        BB.TryGet(BBDataSig.Movement2D, out _mover);
        BB.TryGet(BBDataSig.Facing2D, out _facing);
        BB.TryGet(BBDataSig.Stats, out _stats);
        BB.TryGet(BBDataSig.IntentSource, out _intent);
        _claim = OwnedSlot.KeyFor(this);
    }

    /// <summary>Cued as each swing's hitbox opens, not as the attack begins.</summary>
    protected override bool CuesOnEnter => false;

    protected override void OnEnter()
    {
        base.OnEnter();
        _attacks = Attacks;
        _swing = null;
        _hit = false;
        _authoredShape = _hitShape.Shape;
        _authoredPlace = _hitShape.Transform;
        _hitbox.OnHitRegistered += OnHit;
        _mover?.HoldDirection(_claim, Vector2.Zero);
        StartSwing(0);
    }

    protected override void OnExit()
    {
        base.OnExit();
        _hitbox.OnHitRegistered -= OnHit;
        _hitbox.EndAttack();
        _hitShape.Shape = _authoredShape;
        _hitShape.Transform = _authoredPlace;
        _mover?.ReleaseDirection(_claim);
        _facing?.Release(_claim);
        _orchestrator?.EndAnimFit();
        _swing = null;
        _carriedAt = null;
    }

    protected override void OnProcessPhysics(float delta)
    {
        base.OnProcessPhysics(delta);
        if (_swing == null) { return; }

        // Held from the first tick on, not from entry: the facing turns to the stick at the end of the entry tick.
        _facing?.Hold(_claim);
        // A press during a hit-stop counts, so it is read before the freeze is.
        _queued |= _elapsed >= _swing.QueueFrom - Slack && IsPressed();
        if (_orchestrator?.IsFrozen == true) { return; }

        _elapsed += delta;
        if (_opened)
        {
            // Written so that a number that is not a number closes the hitbox.
            if (!(_elapsed < _swing.Windup + _swing.Active - Slack)) { _hitbox.EndAttack(); }
        }
        else if (_elapsed >= _swing.Windup - Slack)
        {
            Open(_swing);
        }
    }

    // The body is moved here and not in OnProcessPhysics, so a hit that takes it this tick keeps the push it gave.
    protected override void OnSettled(float delta)
    {
        base.OnSettled(delta);
        if (_swing == null) { return; }

        if (_shove is { } shove)
        {
            _mover?.ApplyImpulse(shove);
            _shove = null;
        }

        if (_orchestrator?.IsFrozen != true) { Carry(_swing); }
    }

    protected override void CheckFinished()
    {
        base.CheckFinished();
        if (_orchestrator?.IsFrozen == true) { return; }
        if (_swing == null)
        {
            Finish(OnEndGoTo);
            return;
        }
        if (_hit && OnHitGoTo != null)
        {
            Finish(OnHitGoTo);
            return;
        }
        if (_elapsed < _endsAt - Slack) { return; }

        var next = _index + 1;
        if (next >= _attacks.Count) { next = Loops ? 0 : -1; }
        if (next >= 0 && (AttackAction == null || _queued))
        {
            StartSwing(next);
            return;
        }
        // The body is held still, so what the mover points at is the move input.
        var walksOff = StickEndsChainWait && _mover != null && !_mover.Pointing.IsZeroApprox();
        if (next >= 0 && !walksOff && _elapsed < _endsAt + _swing.ChainWindow - Slack) { return; }

        Finish(OnEndGoTo);
    }

    private void StartSwing(int index)
    {
        _hitbox.EndAttack();
        _index = index;
        _swing = index < _attacks.Count ? _attacks[index] : null;
        _elapsed = 0;
        _opened = false;
        _queued = false;
        _carriedAt = null;
        _shove = null;
        // Free for the rest of this tick, so this swing turns to where the stick points now.
        _facing?.Release(_claim);
        if (_swing == null) { return; }

        var clipEnd = StartClip(_swing);
        double active = _swing.Windup + _swing.Active;
        _endsAt = _swing.Recovery > 0f ? active + _swing.Recovery : System.Math.Max(active, clipEnd);
    }

    // The part of the clip before the blow frame is fitted to the windup. Returns the seconds to the clip's end.
    private double StartClip(MeleeAttack2D swing)
    {
        if (_orchestrator == null) { return 0; }

        var length = _orchestrator.GetAnimationLengthBase(swing.Clip);
        if (swing.Windup == swing.BlowAt || !(length > 0f))
        {
            StartFromTheBeginning(swing.Clip, 0f);
            return length;
        }

        if (!(swing.Windup > 0f))
        {
            var blow = Mathf.Min(swing.BlowAt, length);
            StartFromTheBeginning(swing.Clip, blow);
            return length - blow;
        }

        // A clip that opens on its blow holds that first frame.
        var fitted = length * swing.Windup / Mathf.Max(swing.BlowAt, 0.001f);
        _orchestrator.StartAnimOverDuration(swing.Clip, fitted);
        _orchestrator.SeekPos(0f);
        return length <= swing.BlowAt ? fitted : swing.Windup + length - swing.BlowAt;
    }

    // Asking for the clip already playing carries it on, so the position is set as well.
    private void StartFromTheBeginning(StringName clip, float at)
    {
        _orchestrator!.StartAnim(clip);
        if (_orchestrator.HasAnimationBase(clip)) { _orchestrator.SeekPos(at); }
    }

    private void Open(MeleeAttack2D swing)
    {
        _opened = true;
        _orchestrator?.EndAnimFit();

        var forward = _facing?.Direction ?? Vector2.Right;
        if (swing.FindAreaFor(forward) is { } area)
        {
            _hitShape.Shape = new RectangleShape2D { Size = area.Size };
            _hitShape.GlobalRotation = 0f;
            _hitShape.GlobalPosition = _hitbox.GlobalPosition + area.GetCenter();
        }
        else
        {
            _hitShape.Shape = swing.Shape;
            _hitShape.GlobalRotation = forward.Angle();
            _hitShape.GlobalPosition = _hitbox.GlobalPosition + forward * swing.Reach;
        }

        if (swing.LungeSeconds > 0f) { _carriedAt = forward * swing.Lunge; }
        else { _shove = forward * swing.Lunge; }
        // The body is the source, so a target closer than the area is still pushed away from the attacker.
        _hitbox.StartAttackWith(swing.Effects, Agent, Agent, _stats);
        RaiseCue();
    }

    // Set on every tick, so the body's own movement does not slow the carry.
    private void Carry(MeleeAttack2D swing)
    {
        if (_carriedAt is not { } velocity) { return; }

        var over = !(_elapsed < swing.Windup + swing.LungeSeconds - Slack);
        _mover?.ApplyImpulse(over ? Vector2.Zero : velocity, ImpulseMode.Replace);
        if (over) { _carriedAt = null; }
    }

    private bool IsPressed()
        => AttackAction != null
           && _intent != null
           && _intent.GetPhysicsIntents().TryGetValue(AttackAction, out var intent)
           && intent.TryGetBool(out var pressed)
           && pressed == true;

    private void OnHit(HurtboxComponent2D hurtbox, Core.Combat.IAttackPayload payload) => _hit = true;

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>(base._GetConfigurationWarnings());
        if (Attacks.Count == 0 && NoAttacksWarning is { } empty) { warnings.Add(empty); }
        foreach (var (state, slot) in new[] { (OnEndGoTo, "On End Go To"), (OnHitGoTo, "On Hit Go To") })
        {
            if (state != null && !IsCommittableTarget(state, canPropagateUp: true))
            {
                warnings.Add($"{slot} names '{state.Name}', which no CompoundState around this state holds, so the state "
                             + "never gets there.");
            }
        }

        // A state saved as its own scene has no entity around it to check; it is checked where it is used.
        if (!ConfigWarnings.IsPartOpenedAlone(this)) { AddEntityWarnings(warnings); }

        return warnings.ToArray();
    }

    private void AddEntityWarnings(List<string> warnings)
    {
        // The hitbox is not a [Tool] script, so in the editor it is found by its script and not by its type.
        var hitbox = EntityLookup.EntityScopes(this)
            .SelectMany(scope => scope.FindChildren("*", nameof(Area2D), true, false))
            .FirstOrDefault(ConfigWarnings.RunsScript<HitboxComponent2D>);
        if (hitbox == null) { warnings.Add("No HitboxComponent2D on this entity, so the attack cannot hit."); }
        else if (!hitbox.TryGetFirstChildOfType<CollisionShape2D>(out _))
        {
            warnings.Add($"'{hitbox.Name}' has no CollisionShape2D for a swing to shape and place.");
        }

        var noFacing = ConfigWarnings.RequireEntitySibling<FacingComponent2D>(this,
            "No FacingComponent2D on this entity, so every swing hits to the right.");
        if (noFacing != null) { warnings.Add(noFacing); }
        if (Attacks.Any(swing => swing != null && swing.Lunge != 0f))
        {
            var noMover = ConfigWarnings.RequireEntitySibling<MovementComponent2D>(this,
                "No MovementComponent2D on this entity, so Lunge does nothing.");
            if (noMover != null) { warnings.Add(noMover); }
        }

        if (StickEndsChainWait)
        {
            var noMover = ConfigWarnings.RequireEntitySibling<MovementComponent2D>(this,
                "No MovementComponent2D on this entity, so Stick Ends Chain Wait does nothing.");
            if (noMover != null) { warnings.Add(noMover); }
        }

        if (!ConfigWarnings.TryFindEntitySibling<AnimationOrchestrator>(this, out var orchestrator))
        {
            warnings.Add("No AnimationOrchestrator on this entity, so no swing is ever shown.");
            return;
        }

        foreach (var swing in Attacks.Where(swing => swing is { Clip.IsEmpty: false }))
        {
            foreach (var (library, clip) in orchestrator!.ClipsByLibrary(swing.Clip))
            {
                if (clip == null) { warnings.Add(ConfigWarnings.MissingClip(library, swing.Clip)); }
                else if (swing.BlowAt > clip.Length)
                {
                    warnings.Add($"Blow At is {swing.BlowAt} s, past the end of the '{swing.Clip}' clip, so the blow "
                                 + "frame never shows.");
                }
            }
        }
    }
}
