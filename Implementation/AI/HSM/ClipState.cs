namespace Jmodot.Implementation.AI.HSM;

using System.Collections.Generic;
using Actors;
using BB;
using Core.Stats;
using Core.Visual.Animation.Sprite;
using Shared;
using Visual.Animation.Speed;
using Visual.Animation.Sprite;

/// <summary>
/// A state that plays one clip. It ends after a time or once the body is slow, and says whether the move input steers
/// and turns the body while it runs. A move that needs nothing more needs no code.
/// </summary>
/// <remarks>
/// With <see cref="OnEndGoTo"/> empty the state never ends by itself; another state's rule takes over. A subclass that
/// overrides <c>OnEnter</c>, <c>OnExit</c>, <c>OnProcessPhysics</c> or <c>CheckFinished</c> calls the base.
/// </remarks>
[GlobalClass, Tool]
public partial class ClipState : State, IAnimatedState
{
    // Float steps of 1/60 add up to a hair under a whole number of ticks.
    private const double Slack = 0.0001;

    /// <summary>The clip this state plays, without its direction, as in run.</summary>
    [ExportGroup("Clip")]
    [Export] public StringName Clip { get; private set; } = new();

    /// <summary>How long the state lasts. 0 lasts as long as the clip, and a looping clip never ends by itself.</summary>
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float Seconds { get; private set; }

    /// <summary>
    /// The state also waits until the body is slower than this. 0 does not wait. When set, a looping clip counts as
    /// already played.
    /// </summary>
    [Export(PropertyHint.Range, "0,2000,1,or_greater,suffix:px/s")] public float UntilSlowerThan { get; private set; }

    /// <summary>The state to go to once the time is up and the body is slow enough. Empty stays.</summary>
    [Export(PropertyHint.NodeType, "State")] public State? OnEndGoTo { get; private set; }

    /// <summary>On: the move input steers the body. Off: the body coasts.</summary>
    [ExportGroup("Control")]
    [Export] public bool UsesMoveInput { get; private set; } = true;

    /// <summary>On: the body turns the way it is steered. Off: it keeps facing the way it did.</summary>
    [Export] public bool CanTurn { get; private set; } = true;

    /// <summary>How the clip's speed follows the body's, so legs keep pace. Empty plays the clip at its own speed.</summary>
    [Export] public AnimSpeedProfile? ClipSpeed { get; private set; }

    private IAnimationOrchestrator? _orchestrator;
    private MovementComponent2D? _mover;
    private FacingComponent2D? _facing;
    private IStatProvider? _stats;
    private StringName _claim = null!;
    private AnimSpeedState _speedState;
    private float _speedBefore;
    private double _elapsed;
    private double _played;

    public bool IsAnimated => !Clip.IsEmpty;

    public StringName? AnimationName => Clip;

    public IAnimationOrchestrator? AnimationOrchestrator => _orchestrator;

    protected override void OnInit()
    {
        base.OnInit();
        BB.TryGet(BBDataSig.AnimationOrchestrator, out _orchestrator);
        BB.TryGet(BBDataSig.Movement2D, out _mover);
        BB.TryGet(BBDataSig.Facing2D, out _facing);
        BB.TryGet(BBDataSig.Stats, out _stats);
        _claim = OwnedSlot.KeyFor(this);
    }

    protected override void OnEnter()
    {
        base.OnEnter();
        _elapsed = 0;
        _played = 0;
        if (!UsesMoveInput) { _mover?.HoldDirection(_claim, Vector2.Zero); }
        if (!CanTurn) { _facing?.Hold(_claim); }

        if (_orchestrator == null) { return; }

        if (ClipSpeed != null)
        {
            _speedBefore = _orchestrator.GetSpeedScale();
            _speedState = ClipSpeed.CreateState(_stats);
            ApplyClipSpeed();
        }

        if (Clip.IsEmpty) { return; }

        _orchestrator.StartAnim(Clip);
        // Asking for the clip already playing carries it on. That is right for a loop and wrong for a one-shot.
        if (_orchestrator.HasAnimationBase(Clip) && !_orchestrator.IsAnimationLooping(Clip)) { _orchestrator.SeekPos(0f); }
    }

    protected override void OnExit()
    {
        base.OnExit();
        _mover?.ReleaseDirection(_claim);
        _facing?.Release(_claim);
        if (ClipSpeed != null) { _orchestrator?.SetSpeedScale(_speedBefore); }
    }

    protected override void OnProcessPhysics(float delta)
    {
        base.OnProcessPhysics(delta);
        _elapsed += delta;
        if (_orchestrator == null) { return; }

        if (ClipSpeed != null)
        {
            _speedState = ClipSpeed.Tick(_speedState, delta);
            ApplyClipSpeed();
        }

        if (!_orchestrator.IsFrozen) { _played += delta * _orchestrator.GetSpeedScale(); }
    }

    protected override void CheckFinished()
    {
        base.CheckFinished();
        if (OnEndGoTo == null || !TimeIsUp()) { return; }
        if (UntilSlowerThan > 0f && _mover != null && _mover.Velocity.Length() >= UntilSlowerThan) { return; }

        Finish(OnEndGoTo);
    }

    private bool TimeIsUp()
    {
        if (Seconds > 0f) { return _elapsed >= Seconds - Slack; }
        if (Clip.IsEmpty || _orchestrator == null) { return UntilSlowerThan > 0f; }
        // A clip the animator lacks must not hold the body in this state for good.
        if (!_orchestrator.HasAnimationBase(Clip)) { return true; }
        if (_orchestrator.IsAnimationLooping(Clip)) { return UntilSlowerThan > 0f; }

        return _played >= _orchestrator.GetAnimationLengthBase(Clip) - Slack;
    }

    private void ApplyClipSpeed()
    {
        var velocity = _mover?.Velocity ?? Vector2.Zero;
        // The profile reads a ground-plane velocity, where a 2D body's Y is depth.
        var speed = ClipSpeed!.ExtractSpeed(new Vector3(velocity.X, 0f, velocity.Y));
        _orchestrator!.SetSpeedScale(ClipSpeed.GetAnimSpeedScale(speed, _speedState));
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>(base._GetConfigurationWarnings());
        if (Clip.IsEmpty) { warnings.Add("Clip is empty, so this state plays nothing."); }
        if (OnEndGoTo != null && !IsCommittableTarget(OnEndGoTo, canPropagateUp: true))
        {
            warnings.Add($"On End Go To names '{OnEndGoTo.Name}', which no CompoundState around this state holds, "
                         + "so the state never gets there.");
        }

        // A state saved as its own scene has no entity around it to check; it is checked where it is used.
        if (ConfigWarnings.IsPartOpenedAlone(this)) { return warnings.ToArray(); }

        // Not for a part opened alone: whoever uses the scene picks the next state.
        if (OnEndGoTo == null && (Seconds > 0f || UntilSlowerThan > 0f) && !IsInABaseBeingEdited())
        {
            warnings.Add("On End Go To is empty, so Seconds and Until Slower Than do nothing and this state never ends "
                         + "by itself.");
        }

        AddEntityWarnings(warnings);

        return warnings.ToArray();
    }

    // A machine with no start state, at the root of the edited scene, is one to inherit: its ends are picked there.
    private bool IsInABaseBeingEdited()
    {
        if (!IsInsideTree() || GetTree().EditedSceneRoot is not { } edited) { return false; }
        State top = this;
        while (top.GetParent() is State above) { top = above; }
        return top is CompoundState { InitialSubState: null } && EntityLookup.FindRoot(this) == edited;
    }

    private void AddEntityWarnings(List<string> warnings)
    {
        var loops = false;
        if (!ConfigWarnings.TryFindEntitySibling<AnimationOrchestrator>(this, out var orchestrator))
        {
            warnings.Add("No AnimationOrchestrator on this entity, so the clip is never played.");
        }
        else if (!Clip.IsEmpty)
        {
            foreach (var (library, clip) in orchestrator!.ClipsByLibrary(Clip))
            {
                loops |= clip != null && clip.LoopMode != Godot.Animation.LoopModeEnum.None;
                if (clip == null) { warnings.Add(ConfigWarnings.MissingClip(library, Clip)); }
            }
        }

        if (OnEndGoTo != null && Seconds <= 0f && UntilSlowerThan <= 0f && (Clip.IsEmpty || loops))
        {
            warnings.Add("On End Go To is never reached: with Seconds and Until Slower Than both 0, a looping or "
                         + "empty clip never ends the state.");
        }

        if (UntilSlowerThan > 0f || !UsesMoveInput || ClipSpeed != null)
        {
            var noMover = ConfigWarnings.RequireEntitySibling<MovementComponent2D>(this,
                "No MovementComponent2D on this entity, so Until Slower Than, Uses Move Input and Clip Speed do nothing.");
            if (noMover != null) { warnings.Add(noMover); }
        }

        if (!CanTurn)
        {
            var noFacing = ConfigWarnings.RequireEntitySibling<FacingComponent2D>(this,
                "No FacingComponent2D on this entity, so Can Turn does nothing.");
            if (noFacing != null) { warnings.Add(noFacing); }
        }
    }
}
