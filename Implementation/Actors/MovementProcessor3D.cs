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
    private readonly Attribute? _massAttr;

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
        IMovementStrategy3D? defaultStrategy = null,
        Attribute? massAttr = null)
    {
        this._controller = controller;
        this._stats = statsProvider;
        this._forceReceiver3D = forceReceiver3D;
        this._owner = owner;
        this._stabilityAttr = stabilityAttr;
        this._massAttr = massAttr;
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
        ApplyExternalForces(delta);

        // --- 4. Get Velocity Offset (NOT stored - fresh each frame, friction-independent) ---
        // Apply stability scaling BEFORE the collision-delta isolation logic below,
        // so the already-scaled offset participates in both the Move() and the delta extraction.
        var velocityOffset = ScaleByStability(_forceReceiver3D.GetTotalVelocityOffset(_owner));

        // --- 5. Execute the Final Move with offset ---
        // Store base velocity before adding offset, so we can isolate collision effects
        var baseVelocity = _controller.Velocity;
        var combined = baseVelocity + velocityOffset;
        _controller.SetVelocity(combined);
        _controller.Move();
        this.ResolveSlideImpacts(combined);

        // --- 6. Keep what collision changed, drop the offset ---
        var postCollision = _controller.Velocity;
        this.WarnOnLaunch(combined, postCollision);
        _controller.SetVelocity(WithoutOffset(baseVelocity, combined, postCollision));
    }

    /// <summary>
    /// The velocity to carry into the next tick: what collision did to the move, without the offset. A surface
    /// that stopped an offset took away motion the body never stored, so it leaves no speed away from itself.
    /// </summary>
    private Vector3 WithoutOffset(Vector3 baseVelocity, Vector3 combined, Vector3 postCollision)
    {
        var kept = baseVelocity + (postCollision - combined);
        if (_owner is not CharacterBody3D body) { return kept; }

        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var normal = body.GetSlideCollision(i).GetNormal();
            var earned = Mathf.Max(0f, Mathf.Max(baseVelocity.Dot(normal), postCollision.Dot(normal)));
            var excess = kept.Dot(normal) - earned;
            if (excess > 0f) { kept -= normal * excess; }
        }

        return kept;
    }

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
                _owner, target, moveVelocity, collision.GetNormal(), fallbackStats: _stats, stabilityAttribute: _stabilityAttr, massAttribute: _massAttr);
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

        // 2. Apply external forces
        this.ApplyExternalForces(delta);

        // 3. Get velocity offset (friction-independent)
        // Apply stability scaling BEFORE collision-delta isolation (see ProcessMovement for rationale).
        var velocityOffset = ScaleByStability(_forceReceiver3D.GetTotalVelocityOffset(_owner));

        // 4. Execute the move with offset, isolating collision effects
        var baseVelocity = _controller.Velocity;
        var combined = baseVelocity + velocityOffset;
        _controller.SetVelocity(combined);
        _controller.Move();
        this.ResolveSlideImpacts(combined);

        // 5. Keep what collision changed, drop the offset
        var postCollision = _controller.Velocity;
        _controller.SetVelocity(WithoutOffset(baseVelocity, combined, postCollision));
    }

    /// <summary>
    /// Settle-only tick for recovery states (WallHit / GroundFall): applies pending
    /// impulses, the vertical part of the non-capture forces (gravity, so a body recovering in the air falls)
    /// and Move(). Every other environmental force and every velocity offset is skipped, which keeps a
    /// sustained one (e.g. wave drag) from re-launching the entity mid-recovery.
    /// </summary>
    public void ProcessImpulsesOnly(float delta)
    {
        if (IsSuspended)
        {
            ClearImpulses();
            return;
        }

        DrainImpulses();
        var ambient = _forceReceiver3D.GetTotalForce(_owner) - _forceReceiver3D.GetCaptureForce(_owner);
        _controller.AddVelocity(Vector3.Up * (ScaleByStability(ambient).Y * delta));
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

    private void ApplyExternalForces(float delta)
    {
        var externalForce = this._forceReceiver3D.GetTotalForce(this._owner);
        this._controller.AddVelocity(ScaleByStability(externalForce) * delta);
    }

    /// <summary>
    /// Scales an incoming force/offset vector by the actor's stability resistance factor.
    /// Returns the input unchanged when no stability attribute is wired. This is the single
    /// consumer site; route all external force/offset reads through here to avoid double-dipping.
    /// </summary>
    private Vector3 ScaleByStability(Vector3 force)
    {
        if (_stabilityAttr == null)
        {
            return force;
        }

        var stability = _stats.GetStatValue<float>(_stabilityAttr, 0f);
        return StabilityScaling.ScaleForce(force, stability);
    }
}
