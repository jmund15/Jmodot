namespace Jmodot.Implementation.Actors;

using System.Collections.Generic;
using Core.Actors;
using Core.Combat;
using Core.Combat.Reactions;
using Core.Movement;
using Core.Movement.Strategies;
using Core.Physics;
using Core.Stats;
using Movement.Strategies;
using Shared;
using Physics;

/// <summary>
///     The definitive high-level orchestrator for character movement. Its sole responsibility
///     is to be a pure calculation engine. It takes the active strategy, the character's final
///     modified stats, and a pre-calculated desired direction, and uses them to calculate the
///     final velocity command for the IMovementController. It is a reusable, stateless service
///     called by the character's State Machine.
/// </summary>
public class MovementProcessor2D : IMovementProcessor2D
{
    /// <summary>Two contacts with one collider are one wall face while their normals are within this angle.</summary>
    private static readonly float SameWallDot = Mathf.Cos(Mathf.DegToRad(30f));

    private readonly ICharacterController2D _controller;
    private ExternalForceReceiver2D? _forceReceiver2D;
    private readonly Node2D _owner;
    private IStatProvider _stats;
    private readonly Attribute? _stabilityAttr;
    private readonly Attribute? _massAttr;

    private Vector2 _frameImpulses = Vector2.Zero;
    private bool _frameImpulsesReplace;
    private Vector2 _previousDirection;
    private readonly HashSet<int> _warnedTurnLogicConflicts = new();
    private readonly ContinuingContactTracker _slideContacts = new();

    // A tile map is one collider for all its walls, so the way a wall faces is part of which contact it is.
    private List<(ulong Collider, Vector2 Normal, uint Layers)> _walls = new();
    private List<(ulong Collider, Vector2 Normal, uint Layers)> _wallsBefore = new();

    private readonly IMovementStrategy2D? _default;
    private readonly OwnedSlot<IMovementStrategy2D> _overrideSlot = new("Movement");

    private readonly OwnedSlot<bool> _suspensionSlot = new("Movement");

    /// <summary>Raised after a step for each wall the body met that it was not touching the step before.</summary>
    internal event System.Action<WallHit2D> WallHit = delegate { };

    public MovementProcessor2D(
        ICharacterController2D controller,
        IStatProvider statsProvider,
        ExternalForceReceiver2D? forceReceiver2D,
        Node2D owner,
        Attribute? stabilityAttr = null,
        Attribute? massAttr = null,
        IMovementStrategy2D? defaultStrategy = null)
    {
        this._controller = controller;
        this._stats = statsProvider;
        this._forceReceiver2D = forceReceiver2D;
        this._owner = owner;
        this._stabilityAttr = stabilityAttr;
        this._massAttr = massAttr;
        this._default = defaultStrategy;
    }

    /// <summary>
    /// Replaces the stats and the force receiver. For an owner that must publish the processor before it can find them.
    /// </summary>
    internal void Bind(IStatProvider statsProvider, ExternalForceReceiver2D? forceReceiver2D)
    {
        _stats = statsProvider;
        _forceReceiver2D = forceReceiver2D;
    }

    public IMovementStrategy2D? ActiveStrategy => _overrideSlot.Value ?? _default;

    public bool TryClaimStrategyOverride(StringName owner, IMovementStrategy2D? strategy)
    {
        if (strategy == null)
        {
            ReleaseStrategyOverride(owner);
            return true;
        }

        return _overrideSlot.TryClaim(owner, strategy, _owner, "Strategy override");
    }

    public void ReleaseStrategyOverride(StringName owner)
    {
        if (_overrideSlot.Owner == owner) { _overrideSlot.Clear(); }
    }

    /// <summary>
    ///     The main update loop for continuous movement. It is called by the active State,
    ///     which provides all necessary contextual information.
    /// </summary>
    public bool IsSuspended => _suspensionSlot.IsClaimed;

    public bool TryClaimSuspension(StringName owner, SuspensionVelocityPolicy velocityPolicy = SuspensionVelocityPolicy.Preserve)
    {
        if (!_suspensionSlot.TryClaim(owner, true, _owner, "Movement suspension"))
        {
            return false;
        }

        // Impulses are discarded, not queued: without this drain, every knockback landed while
        // suspended would sum in _frameImpulses and discharge as one launch on release.
        ClearImpulses();
        if (velocityPolicy == SuspensionVelocityPolicy.Zero) { _controller.SetVelocity(Vector2.Zero); }

        return true;
    }

    public void ReleaseSuspension(StringName owner)
    {
        _suspensionSlot.TryRelease(owner, _owner, "Movement suspension");
    }

    public void ProcessMovement(IMovementStrategy2D strategy2D, Vector2 desiredDirection, float delta)
    {
        if (IsSuspended)
        {
            ClearImpulses();
            return;
        }

        // --- 0. Pre-process Turn Rate (if strategy has a composable TurnProfile) ---
        var inputVelocity = this._controller.Velocity;

        if (strategy2D is BaseMovementStrategy2D { TurnProfile: { } profile } baseStrategy)
        {
            if (baseStrategy.HasInternalTurnLogic && _warnedTurnLogicConflicts.Add(baseStrategy.GetHashCode()))
            {
                JmoLogger.Warning(baseStrategy,
                    "TurnProfile is set on a strategy with internal turn logic. Both will apply.");
            }

            desiredDirection = profile.Apply(_previousDirection, desiredDirection, inputVelocity, _stats, delta);
        }

        // --- 1. Calculate Character-Driven Velocity via the Strategy ---
        var characterVelocity =
            strategy2D.CalculateVelocity(
                inputVelocity, desiredDirection, _previousDirection, _stats, delta);

        // Update previous direction from strategy output (reflects any turn rate clamping)
        if (!characterVelocity.IsZeroApprox()) { _previousDirection = characterVelocity.Normalized(); }

        _controller.SetVelocity(characterVelocity);

        // --- 2. Apply Impulses (stored in velocity) ---
        DrainImpulses();

        // --- 3. Apply External Forces (stored - will be affected by friction next frame) ---
        ApplyExternalForces(delta);

        // --- 4. Get Velocity Offset (NOT stored - fresh each frame, friction-independent) ---
        // Apply stability scaling BEFORE the collision-delta isolation logic below,
        // so the already-scaled offset participates in both the Move() and the delta extraction.
        var velocityOffset = ScaleByStability(_forceReceiver2D?.GetTotalVelocityOffset(_owner) ?? Vector2.Zero);

        // --- 5. Execute the Final Move with offset ---
        var baseVelocity = _controller.Velocity;
        var combined = baseVelocity + velocityOffset;
        _controller.SetVelocity(combined);
        _controller.Move();
        this.ResolveSlideImpacts(combined);

        // --- 6. Keep what collision changed, drop the offset ---
        var postCollision = _controller.Velocity;
        _controller.SetVelocity(WithoutOffset(baseVelocity, combined, postCollision));
        ReportWallHits(combined);
    }

    /// <summary>
    /// The velocity to carry into the next tick: what collision did to the move, without the offset. A surface
    /// that stopped an offset took away motion the body never stored, so it leaves no speed away from itself.
    /// </summary>
    private Vector2 WithoutOffset(Vector2 baseVelocity, Vector2 combined, Vector2 postCollision)
    {
        var kept = baseVelocity + (postCollision - combined);
        if (_owner is not CharacterBody2D body) { return kept; }

        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var normal = body.GetSlideCollision(i).GetNormal();
            var earned = Mathf.Max(0f, Mathf.Max(baseVelocity.Dot(normal), postCollision.Dot(normal)));
            var excess = kept.Dot(normal) - earned;
            if (excess > 0f) { kept -= normal * excess; }
        }

        return kept;
    }

    private void ResolveSlideImpacts(Vector2 moveVelocity)
    {
        _slideContacts.Advance();
        if (_owner is not CharacterBody2D body) { return; }
        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var collision = body.GetSlideCollision(i);
            // By id first: a standing contact (the floor, every tick) needs no managed wrapper for its collider.
            var id = collision.GetColliderId();
            if (!_slideContacts.TryBeginContact(id)) { continue; }
            if (collision.GetCollider() is not Node target) { continue; }
            var normal = collision.GetNormal();
            var impact = ImpactPhysics.ResolveEntityContact(_owner, target,
                HitContextAdapter.To3D(moveVelocity), HitContextAdapter.To3D(normal),
                fallbackStats: _stats, stabilityAttribute: _stabilityAttr, massAttribute: _massAttr);
            if (impact.Outcome is ImpactSolveOutcome.Separating or ImpactSolveOutcome.Inactive) { _slideContacts.CancelContact(id); }
        }
    }

    // Kept apart from _slideContacts, which forgets a contact it could not resolve so that it can be tried again.
    private void ReportWallHits(Vector2 moveVelocity)
    {
        (_walls, _wallsBefore) = (_wallsBefore, _walls);
        _walls.Clear();
        if (_owner is not CharacterBody2D body) { return; }
        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var collision = body.GetSlideCollision(i);
            var normal = collision.GetNormal();
            if (IsFloorOrCeiling(body, normal)) { continue; }
            var id = collision.GetColliderId();
            var layers = PhysicsServer2D.BodyGetCollisionLayer(collision.GetColliderRid());
            var touching = Touches(_wallsBefore, id, normal) || Touches(_walls, id, normal);
            _walls.Add((id, normal, layers));
            if (!touching && collision.GetCollider() is Node met) { WallHit(new WallHit2D(normal, moveVelocity, met, layers)); }
        }
    }

    /// <summary>The normal of each wall on <paramref name="layers"/> that the last move was touching.</summary>
    internal IEnumerable<Vector2> TouchedWalls(uint layers)
    {
        foreach (var wall in _walls)
        {
            if ((wall.Layers & layers) != 0) { yield return wall.Normal; }
        }
    }

    private static bool Touches(List<(ulong Collider, Vector2 Normal, uint Layers)> walls, ulong collider, Vector2 normal)
    {
        foreach (var wall in walls)
        {
            if (wall.Collider == collider && wall.Normal.Dot(normal) > SameWallDot) { return true; }
        }

        return false;
    }

    // A floating body has no floor: everything it meets is a wall.
    private static bool IsFloorOrCeiling(CharacterBody2D body, Vector2 normal)
        => body.MotionMode == CharacterBody2D.MotionModeEnum.Grounded
           && Mathf.Abs(normal.Dot(body.UpDirection)) >= Mathf.Cos(body.FloorMaxAngle + 0.01f);

    /// <summary>
    ///     An update loop for states where the character is passive (e.g., stunned, interacting).
    ///     It does not run a movement strategy but still applies gravity and other external forces.
    /// </summary>
    public void ProcessExternalForcesOnly(float delta)
    {
        if (IsSuspended)
        {
            ClearImpulses();
            return;
        }

        // No strategy is run. We respect the velocity set by other systems (e.g., knockback impulse).
        // 1. Still apply any impulses that might occur
        DrainImpulses();

        // 2. Apply external forces
        this.ApplyExternalForces(delta);

        // 3. Get velocity offset (friction-independent)
        // Apply stability scaling BEFORE collision-delta isolation (see ProcessMovement for rationale).
        var velocityOffset = ScaleByStability(_forceReceiver2D?.GetTotalVelocityOffset(_owner) ?? Vector2.Zero);

        // 4. Execute the move with offset, isolating collision effects
        var baseVelocity = _controller.Velocity;
        var combined = baseVelocity + velocityOffset;
        _controller.SetVelocity(combined);
        _controller.Move();
        this.ResolveSlideImpacts(combined);

        // 5. Keep what collision changed, drop the offset
        var postCollision = _controller.Velocity;
        _controller.SetVelocity(WithoutOffset(baseVelocity, combined, postCollision));
        ReportWallHits(combined);
    }

    /// <summary>
    ///     Applies an instantaneous change in velocity to the character controller.
    ///     This is the primary method for all impulse-based mechanics.
    /// </summary>
    /// <param name="impulse">The velocity vector to add to the character's current velocity.</param>
    /// <param name="mode">
    /// <see cref="ImpulseMode.Replace"/> discards any impulse already queued this frame and latches
    /// the frame to SET rather than add, so the strategy's velocity is overridden too. A later Add
    /// in the same frame composes on top of the replaced value; a later Replace wins outright.
    /// </param>
    public void ApplyImpulse(Vector2 impulse, ImpulseMode mode = ImpulseMode.Add)
    {
        if (mode == ImpulseMode.Replace)
        {
            _frameImpulses = impulse;
            _frameImpulsesReplace = true;
            return;
        }

        _frameImpulses += impulse;
    }

    /// <summary>
    /// Hands the frame's accumulated impulse to the controller and clears it. Replace overrides
    /// whatever the strategy just wrote; Add composes on top of it.
    /// </summary>
    private void DrainImpulses()
    {
        if (_frameImpulsesReplace)
        {
            _controller.SetVelocity(_frameImpulses);
        }
        else
        {
            _controller.AddVelocity(_frameImpulses);
        }

        ClearImpulses();
    }

    /// <summary>
    ///     Discards any pending impulses that have not yet been applied.
    ///     Useful when transitioning between states that should not carry over queued impulses.
    /// </summary>
    public void ClearImpulses()
    {
        _frameImpulses = Vector2.Zero;
        _frameImpulsesReplace = false;
    }

    private void ApplyExternalForces(float delta)
    {
        // TODO: this force receiver should also handle gravity, instead of being hardcoded above.
        if (_forceReceiver2D == null) { return; }
        var externalForce = this._forceReceiver2D.GetTotalForce(this._owner);
        this._controller.AddVelocity(ScaleByStability(externalForce) * delta);
    }

    /// <summary>
    /// Scales an incoming force/offset vector by the actor's stability resistance factor.
    /// Returns the input unchanged when no stability attribute is wired. This is the single
    /// consumer site; route all external force/offset reads through here to avoid double-dipping.
    /// </summary>
    private Vector2 ScaleByStability(Vector2 force)
    {
        if (_stabilityAttr == null)
        {
            return force;
        }

        var stability = _stats.GetStatValue<float>(_stabilityAttr, 0f);
        return StabilityScaling.ScaleForce(force, stability);
    }
}
