namespace Jmodot.Core.Actors;

using Movement.Strategies;

public interface IMovementProcessor3D : IImpulseReceiver3D
{
    void ProcessMovement(IMovementStrategy3D strategy, Vector3 desiredDirection, float delta);
    void ProcessExternalForcesOnly(float delta);

    /// <summary>
    /// Settle-only physics tick for recovery states (WallHit / GroundFall) that must
    /// progress collision but not be re-affected by sustained environmental forces or
    /// velocity offsets. Applies pending impulses (one-shot), the vertical part of the
    /// non-capture forces (gravity) and runs Move(); skips the rest of the
    /// ExternalForceReceiver aggregate. Used to prevent wave-drag feedback loops
    /// during post-capture animation states.
    /// </summary>
    void ProcessImpulsesOnly(float delta);

    void ClearImpulses();

    /// <summary>
    /// Counts each time the queued impulse is emptied: a pump entry point draining it into the controller, a suspended
    /// tick or claim discarding it, or <see cref="ClearImpulses"/>. An impulse applied at count N has landed (or been
    /// dropped) once the count exceeds N, whichever node ticks first. Never decreases.
    /// </summary>
    ulong ImpulseFlushCount { get; }

    /// <summary>
    /// The default movement strategy supplied at construction. Immutable. May be null
    /// for processors that always pass a strategy explicitly to ProcessMovement(strategy, ...).
    /// </summary>
    IMovementStrategy3D? Default { get; }

    /// <summary>
    /// The currently-active strategy: override slot if set, else Default. May be null
    /// if neither is set (caller should not invoke ProcessMovement(direction, delta) in
    /// that case).
    /// </summary>
    IMovementStrategy3D? ActiveStrategy { get; }

    /// <summary>
    /// Claims the single override slot for <paramref name="owner"/>. The same owner swaps its strategy;
    /// a null <paramref name="strategy"/> releases that owner's claim and returns true. While another
    /// owner holds the slot the claim is rejected (false, with a warning).
    /// </summary>
    /// <param name="owner">
    /// One key per claimant, from <see cref="Jmodot.Implementation.Shared.OwnedSlot.KeyFor"/>. Every claim
    /// must be released, or it blocks all later claimants.
    /// </param>
    bool TryClaimStrategyOverride(StringName owner, IMovementStrategy3D? strategy);

    /// <summary>
    /// Releases the override slot so ActiveStrategy falls back to Default. Silent no-op unless
    /// <paramref name="owner"/> holds the slot.
    /// </summary>
    void ReleaseStrategyOverride(StringName owner);

    /// <summary>
    /// Tick the processor using ActiveStrategy. Resolves override-or-default internally.
    /// Throws InvalidOperationException if both override and Default are null.
    /// </summary>
    void ProcessMovement(Vector3 desiredDirection, float delta);

    /// <summary>
    /// Claim exclusive positional authority, suspending the processor's own movement pump.
    /// While suspended the owner is responsible for the body's position: the strategy, gravity,
    /// external forces, velocity offsets and Move() are all skipped by every pump entry point.
    /// Impulses are DISCARDED, not queued — the claim clears the pending-impulse accumulator and
    /// each suspended tick clears it again, so only an impulse applied after release ever lands.
    /// Returns false (and warns) when a different owner already holds the claim; re-claiming as
    /// the current owner is idempotent and succeeds.
    /// </summary>
    /// <param name="velocityPolicy">Whether the claim also zeroes the controller's velocity. Preserve by default —
    /// zeroing is opt-in, for a claimant whose release must not resume the body's pre-claim vector.</param>
    bool TryClaimSuspension(StringName owner, SuspensionVelocityPolicy velocityPolicy = SuspensionVelocityPolicy.Preserve);

    /// <summary>
    /// Release a suspension claim. No-op + Warning when the caller does not hold it.
    /// The claim is not reference-counted — one release by the owner clears it.
    /// </summary>
    void ReleaseSuspension(StringName owner);

    /// <summary>True while a suspension claim is held and every pump entry point is short-circuited.</summary>
    bool IsSuspended { get; }
}
