namespace Jmodot.Implementation.Actors;

using System;
using System.Collections.Generic;
using AI.BB;
using Core.Actors;
using Core.AI.BB;
using Core.Combat;
using Core.Combat.Reactions;
using Core.Components;
using Core.Input;
using Core.Movement;
using Core.Stats;
using Movement;
using Movement.Strategies;
using Shared;
using Stats;

/// <summary>
/// Moves a 2D body, and is the only thing that should. Each physics tick it runs the claimed strategy, else
/// <see cref="DefaultStrategy"/>, toward the held direction, else the <see cref="MoveAction"/> input. With no strategy
/// the body coasts, still pushed by impulses and outside forces.
/// </summary>
/// <remarks>
/// A direct child of a <see cref="CharacterBody2D"/>, started by an entity initializer. It publishes its
/// <see cref="IMovementProcessor2D"/> under <see cref="BBDataSig.MovementProcessor"/> before any component
/// initializes, then sets <see cref="BBDataSig.CharacterController"/> and <see cref="BBDataSig.Movement2D"/>. It reads
/// <see cref="BBDataSig.Stats"/>, <see cref="BBDataSig.IntentSource"/>, <see cref="BBDataSig.ExternalForceReceiver"/>
/// and <see cref="BBDataSig.CombatLog"/>, each optional.
/// </remarks>
[GlobalClass, Tool]
public partial class MovementComponent2D : Node, IComponent, IBlackboardProvider
{
    /// <summary>How the body moves when no state says otherwise. Empty leaves it coasting.</summary>
    [Export] public BaseMovementStrategy2D? DefaultStrategy { get; private set; }

    /// <summary>The input that steers the body, such as Move. Empty for a body no player steers.</summary>
    [Export] public InputAction? MoveAction { get; private set; }

    /// <summary>
    /// What is a wall to this body, for Wall Hit and for the conditions that ask about walls. Leave characters out, or
    /// running into one is running into a wall.
    /// </summary>
    [Export(PropertyHint.Layers2DPhysics)] public uint WallLayers { get; private set; } = uint.MaxValue;

    /// <summary>The stat that resists outside forces and being shoved by bodies it bumps into. Empty resists nothing.</summary>
    [Export] public Core.Stats.Attribute? StabilityAttribute { get; private set; }

    /// <summary>The stat for how heavy the body is when it bumps into another. Empty counts as 1.</summary>
    [Export] public Core.Stats.Attribute? MassAttribute { get; private set; }

    private MovementProcessor2D? _processor;
    private CharacterBodyController2D? _controller;
    private IIntentSource? _intent;
    private CombatLog? _combatLog;
    private readonly OwnedSlot<Vector2> _heldDirection = new("Movement");

    /// <summary>
    /// Raised once for each wall on <see cref="WallLayers"/> the body meets, after it has moved. The same fact is logged to the body's
    /// <see cref="CombatLog"/> when it has one. States have already run by then, so they read it on the next tick.
    /// </summary>
    public event Action<WallHit2D> WallHit = delegate { };

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    /// <summary>How fast the body is going, in pixels per second.</summary>
    public Vector2 Velocity => _controller?.Velocity ?? Vector2.Zero;

    /// <summary>
    /// The way the body was steered on the last tick: the held direction, else the input. Its length is how far the
    /// stick was pushed, and it is zero when nothing steers. A push from a hit does not change it.
    /// </summary>
    public Vector2 Direction { get; private set; }

    /// <summary>
    /// The way the body is pointed by whoever steers it: <see cref="Direction"/>, and while the body is held still, the
    /// input. A body can be turned where it stands.
    /// </summary>
    public Vector2 Pointing { get; private set; }

    public (StringName Key, object Value)? Provision
    {
        get
        {
            if (_processor == null)
            {
                if (GetParent() is not CharacterBody2D body) { return null; }
                _controller = new CharacterBodyController2D(body);
                _processor = new MovementProcessor2D(_controller, new DummyStatProvider(), null, body,
                    StabilityAttribute, MassAttribute, DefaultStrategy);
                _processor.WallHit += OnWallHit;
            }

            return (BBDataSig.MovementProcessor, _processor);
        }
    }

    public bool Initialize(IBlackboard bb)
    {
        if (Provision == null)
        {
            JmoLogger.Debug(this, "The parent is not a CharacterBody2D, so there is nothing to move.");
            return false;
        }

        bb.TryGet<IStatProvider>(BBDataSig.Stats, out var stats);
        bb.TryGet<ExternalForceReceiver2D>(BBDataSig.ExternalForceReceiver, out var forces);
        bb.TryGet<IIntentSource>(BBDataSig.IntentSource, out _intent);
        bb.TryGet<CombatLog>(BBDataSig.CombatLog, out _combatLog);
        _processor!.Bind(stats ?? new DummyStatProvider(), forces);
        bb.Set(BBDataSig.CharacterController, (ICharacterController2D)_controller!);
        bb.Set(BBDataSig.Movement2D, this);

        if (MoveAction != null && _intent == null)
        {
            JmoLogger.Warning(this, "Move Action is set, but nothing on this body reads input, so it is never steered.");
        }

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize() { }

    public Node GetUnderlyingNode() => this;

    /// <summary>
    /// Steers the body toward <paramref name="direction"/> instead of the input until <paramref name="owner"/> lets go;
    /// zero holds it still. The same owner may change the direction. While another owner holds it the call is refused
    /// (false, with a warning).
    /// </summary>
    public bool HoldDirection(StringName owner, Vector2 direction)
        => _heldDirection.TryClaim(owner, direction, this, "Held direction");

    /// <summary>Gives steering back to the input. Does nothing unless <paramref name="owner"/> holds it.</summary>
    public void ReleaseDirection(StringName owner)
    {
        if (_heldDirection.Owner == owner) { _heldDirection.Clear(); }
    }

    /// <inheritdoc cref="IImpulseReceiver2D.ApplyImpulse"/>
    public void ApplyImpulse(Vector2 impulse, ImpulseMode mode = ImpulseMode.Add)
    {
        if (_processor == null)
        {
            JmoLogger.Warning(this, "Impulse dropped: this body's movement has not started.");
            return;
        }

        _processor.ApplyImpulse(impulse, mode);
    }

    /// <summary>
    /// The normal, out of the wall, of each wall on <see cref="WallLayers"/> that the body was touching after its last
    /// move. A body standing still against a wall still touches it.
    /// </summary>
    public IEnumerable<Vector2> TouchedWalls()
        => _processor?.TouchedWalls(WallLayers) ?? [];

    public override void _Ready()
    {
        // In the editor this would be saved into the scene as an authored order.
        if (!Engine.IsEditorHint()) { PhysicsOrder.ApplyIfDefault(this, PhysicsOrder.Movement2D); }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsInitialized) { return; }

        var input = ReadMoveInput();
        Direction = _heldDirection.IsClaimed ? _heldDirection.Value : input;
        Pointing = Direction.IsZeroApprox() ? input : Direction;
        var strategy = _processor!.ActiveStrategy;
        if (strategy == null)
        {
            _processor.ProcessExternalForcesOnly((float)delta);
            return;
        }

        _processor.ProcessMovement(strategy, Direction, (float)delta);
    }

    /// <summary>The move input now, also before this component has taken it this tick.</summary>
    public Vector2 ReadMoveInput()
        => _intent != null && MoveAction != null
           && _intent.GetPhysicsIntents().TryGetValue(MoveAction, out var intent) && intent.TryGetVector2(out var stick)
            ? stick!.Value
            : Vector2.Zero;

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (GetParent() is not CharacterBody2D)
        {
            warnings.Add("Moves nothing: put it directly under a CharacterBody2D.");
        }

        if (WallLayers == 0) { warnings.Add("Wall Layers is empty, so nothing is a wall to this body."); }

        warnings.AddRange(ConfigWarnings.SetupFaults(this));
        return warnings.ToArray();
    }

    private void OnWallHit(WallHit2D hit)
    {
        if ((hit.ColliderLayers & WallLayers) == 0) { return; }

        _combatLog?.Log(hit);
        WallHit(hit);
    }

    #region Test Helpers
#if TOOLS
    internal void SetDefaultStrategyForTest(BaseMovementStrategy2D? strategy) => DefaultStrategy = strategy;
    internal void SetMoveActionForTest(InputAction? action) => MoveAction = action;
#endif
    #endregion
}
