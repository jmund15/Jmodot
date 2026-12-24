namespace Jmodot.Implementation.Actors;

using System.Collections.Generic;
using Godot;
using Core.Actors;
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
public class MovementProcessor3D : IMovementProcessor3D
{
    private readonly ICharacterController3D _controller;
    private readonly ExternalForceReceiver3D _forceReceiver3D;
    private readonly Node3D _owner;
    private readonly IStatProvider _stats;
    private readonly Attribute? _stabilityAttr;

    private Vector3 _frameImpulses = Vector3.Zero;
    private bool _frameImpulsesReplace;
    private Vector3 _previousDirection;
    private readonly HashSet<int> _warnedTurnLogicConflicts = new();
    private readonly ContinuingContactTracker _slideContacts = new();

    private readonly IMovementStrategy3D? _default;
    private readonly OwnedSlot<IMovementStrategy3D> _overrideSlot = new("Movement");

    private readonly OwnedSlot<bool> _suspensionSlot = new("Movement");

    /// <summary>Speed a launch must clear before it is worth reporting at all, in m/s.</summary>
    private const float LaunchSpeedFloor = 30f;

    /// <summary>How much faster than it entered a move a body must leave it to count as launched.</summary>
    private const float LaunchGainFactor = 2f;

    public MovementProcessor3D(
        ICharacterController3D controller,
        IStatProvider statsProvider,
        ExternalForceReceiver3D forceReceiver3D,
        Node3D owner,
        Attribute? stabilityAttr = null,
        IMovementStrategy3D? defaultStrategy = null)
    {
        this._controller = controller;
        this._stats = statsProvider;
        this._forceReceiver3D = forceReceiver3D;
        this._owner = owner;
        this._stabilityAttr = stabilityAttr;
        this._default = defaultStrategy;
    }

    public IMovementStrategy3D? Default => _default;

    public IMovementStrategy3D? ActiveStrategy => _overrideSlot.Value ?? _default;

    public bool TryClaimStrategyOverride(StringName owner, IMovementStrategy3D? strategy)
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
        if (velocityPolicy == SuspensionVelocityPolicy.Zero) { _controller.SetVelocity(Vector3.Zero); }

        return true;
    }

    public void ReleaseSuspension(StringName owner)
    {
        _suspensionSlot.TryRelease(owner, _owner, "Movement suspension");
    }

    public void ProcessMovement(Vector3 desiredDirection, float delta)
    {
        if (IsSuspended)
        {
            ClearImpulses();
            return;
        }

        var active = ActiveStrategy;
        if (active == null)
        {
            throw new System.InvalidOperationException(
                "MovementProcessor3D.ProcessMovement(direction, delta) called with neither override nor Default set. " +
                "Pass a defaultStrategy at construction or call TryClaimStrategyOverride first.");
        }
        ProcessMovement(active, desiredDirection, delta);
    }

    /// <summary>
    ///     The main update loop for continuous movement. It is called by the active State,
    ///     which provides all necessary contextual information.
    /// </summary>
    public void ProcessMovement(IMovementStrategy3D strategy3D, Vector3 desiredDirection, float delta)
    {
        if (IsSuspended)
        {
            ClearImpulses();
            return;
        }

        // --- 0. Pre-process Turn Rate (if strategy has a composable TurnProfile) ---
        var inputVelocity = this._controller.Velocity;

        if (strategy3D is BaseMovementStrategy3D { TurnProfile: { } profile } baseStrategy)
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
            strategy3D.CalculateVelocity(inputVelocity, desiredDirection, _previousDirection, this._stats, delta);

        // Update previous direction from strategy output (reflects any turn rate clamping)
        var flatVel = new Vector3(characterVelocity.X, 0, characterVelocity.Z);
        if (!flatVel.IsZeroApprox()) { _previousDirection = flatVel.Normalized(); }

        _controller.SetVelocity(characterVelocity);

        // --- 2. Apply Impulses (stored in velocity) ---
        DrainImpulses();

        // --- 3. Apply External Forces (stored - will be affected by friction next frame) ---
        // --- 4. ...and take the velocity offset (NOT stored - fresh each frame, friction-independent) ---
        var velocityOffset = ApplyExternalForces(delta);

        // --- 5. Execute the Final Move with offset ---
        // Store base velocity before adding offset, so we can isolate collision effects
        var baseVelocity = _controller.Velocity;
        var combined = baseVelocity + velocityOffset;
        _controller.SetVelocity(combined);
        _controller.Move();
        this.ResolveSlideImpacts(combined - _forceReceiver3D.RecentCarry);

        // --- 6. Isolate collision delta and apply to base velocity only ---
        // After MoveAndSlide, velocity may differ from combined due to collisions.
        // We extract what collision changed and apply that to the base velocity,
        // discarding the offset cleanly without corrupting post-collision velocity.
        var postCollision = _controller.Velocity;
        this.WarnOnLaunch(combined, postCollision);
        var collisionDelta = postCollision - combined;
        _controller.SetVelocity(baseVelocity + OwnPartOf(collisionDelta, velocityOffset));
    }

    /// <summary>
    /// Strikes what the move ran into. <paramref name="moveVelocity"/> leaves out what carries the body: bodies in one
    /// current share its motion, so they touch at the speed they move against it and do not knock each other out of it.
    /// </summary>
    private void ResolveSlideImpacts(Vector3 moveVelocity)
    {
        _slideContacts.Advance();
        if (_owner is not CharacterBody3D body) { return; }
        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var collision = body.GetSlideCollision(i);
            // By id first: a standing contact (the floor, every tick) needs no managed wrapper for its collider.
            var id = collision.GetColliderId();
            if (!_slideContacts.TryBeginContact(id)) { continue; }
            if (collision.GetCollider() is not Node target) { continue; }
            var impact = ImpactPhysics.ResolveEntityContact(
                _owner, target, moveVelocity, collision.GetNormal(), fallbackStats: _stats, stabilityAttribute: _stabilityAttr);
            if (impact.Outcome is ImpactSolveOutcome.Separating or ImpactSolveOutcome.Inactive) { _slideContacts.CancelContact(id); }
        }
    }

    /// <summary>
    /// Warns when collision resolution ADDED speed to the move — the only way a body leaves a
    /// move faster than it entered it. Gravity passes any absolute speed floor within seconds
    /// while touching nothing, so the slide count is what separates a launch from free fall.
    /// </summary>
    private void WarnOnLaunch(Vector3 preMoveVelocity, Vector3 postMoveVelocity)
    {
        if (this._owner is not CharacterBody3D body) { return; }

        var slideCount = body.GetSlideCollisionCount();
        if (slideCount == 0) { return; }

        var postSpeed = postMoveVelocity.Length();
        var threshold = Mathf.Max(LaunchSpeedFloor, LaunchGainFactor * preMoveVelocity.Length());
        if (postSpeed <= threshold) { return; }

        var collisions = new List<string>();
        for (var i = 0; i < slideCount; i++)
        {
            var collider = body.GetSlideCollision(i).GetCollider();
            collisions.Add(collider is Node node ? node.Name : collider?.GetType().Name ?? "<null>");
        }

        JmoLogger.Warning(this,
            $"[Movement] launch speed={postSpeed:F2} threshold={threshold:F2} "
            + $"pre={preMoveVelocity} post={postMoveVelocity} floor={this._controller.IsOnFloor} "
            + $"slides={slideCount} colliders=[{string.Join(", ", collisions)}]");
    }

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

        // 2-3. Apply external forces and take the velocity offset (friction-independent)
        var velocityOffset = this.ApplyExternalForces(delta);

        // 4. Execute the move with offset, isolating collision effects
        var baseVelocity = _controller.Velocity;
        var combined = baseVelocity + velocityOffset;
        _controller.SetVelocity(combined);
        _controller.Move();
        this.ResolveSlideImpacts(combined - _forceReceiver3D.RecentCarry);

        // 5. Apply collision delta to base velocity only
        var postCollision = _controller.Velocity;
        var collisionDelta = postCollision - combined;
        _controller.SetVelocity(baseVelocity + OwnPartOf(collisionDelta, velocityOffset));
    }

    /// <summary>
    /// Settle-only tick for recovery states (WallHit / GroundFall): applies pending
    /// impulses + Move(), but skips ExternalForceReceiver aggregate. Prevents sustained
    /// environmental forces (e.g. wave drag) from re-launching the entity mid-recovery.
    /// </summary>
    public void ProcessImpulsesOnly(float delta)
    {
        if (IsSuspended)
        {
            ClearImpulses();
            return;
        }

        DrainImpulses();
        var moveVelocity = _controller.Velocity;
        _controller.Move();
        this.ResolveSlideImpacts(moveVelocity);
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
    public void ApplyImpulse(Vector3 impulse, ImpulseMode mode = ImpulseMode.Add)
    {
        if (mode == ImpulseMode.Replace)
        {
            _frameImpulses = impulse;
            _frameImpulsesReplace = true;
            return;
        }

        _frameImpulses += impulse;
    }

    public ulong ImpulseFlushCount { get; private set; }

    public void ClearImpulses()
    {
        _frameImpulses = Vector3.Zero;
        _frameImpulsesReplace = false;
        ImpulseFlushCount++;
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
    /// What a collision took from the body's own velocity. The offset pays first, up to all of itself, because what
    /// stops a carried body stops its carry: charged to the body, the stopped carry would throw it backwards.
    /// </summary>
    private static Vector3 OwnPartOf(Vector3 collisionDelta, Vector3 offset)
    {
        var way = offset.Normalized();
        return collisionDelta + (way * Mathf.Clamp(-collisionDelta.Dot(way), 0f, offset.Length()));
    }

    /// <summary>
    /// Adds what pushes the body from outside to its velocity, and returns the offset for this tick's move alone. The
    /// receiver has already taken off what the body resists.
    /// </summary>
    private Vector3 ApplyExternalForces(float delta)
    {
        var push = _forceReceiver3D.Resolve(_owner, _stats);
        _controller.AddVelocity((push.Acceleration * delta) + push.Toss);
        return push.Drift + push.Carry;
    }
}
