namespace Jmodot.Implementation.Following;

using Core.Shared;
using Godot;
using GCol = Godot.Collections;

/// <summary>
/// Abstract base Resource for "pull a follower toward a target" motion math
/// in 3D. Stateless by design — a single <c>.tres</c> can be shared across
/// any number of concurrent follows. Per-follower mutable state lives in
/// <see cref="FollowState3D"/> instances owned by the consumer.
///
/// <para>
/// <b>Portability contract:</b> this type and its subclasses are pure math.
/// They take <see cref="Vector3"/> positions and velocities in, return a
/// <see cref="Vector3"/> impulse out. They do NOT dispatch the impulse
/// themselves — the consumer decides where the resulting velocity delta
/// lands (a <c>MovementProcessor3D.ApplyImpulse</c>, a direct velocity
/// additive, an AI steering blend, etc.). Follow is a math library, not an
/// actor framework.
/// </para>
///
/// <para>
/// <b>Subclass rules:</b> concrete subclasses MUST be marked
/// <c>[GlobalClass, Tool]</c> — otherwise <c>.tres</c> files deserialize
/// as bare <see cref="Resource"/> and throw <see cref="System.InvalidCastException"/>
/// on type-checked access (see the Tool-attribute cascade rule).
/// </para>
///
/// <para>
/// <b>Composition via modifiers:</b> an optional <see cref="Modifiers"/>
/// array layers additional impulse contributions on top of the base
/// <see cref="ComputeImpulse"/> result. See <see cref="FollowModifier3D"/>.
/// Call <see cref="ComputeAndModifyImpulse"/> to run both in one step.
/// </para>
/// </summary>
[GlobalClass, Tool]
public abstract partial class FollowStrategy3D : Resource, IResourceConfigurationWarnings
{
    /// <summary>
    /// Optional list of juice/modulation layers applied in order after
    /// <see cref="ComputeImpulse"/>. Null or empty means no modulation.
    /// Null entries inside the array are skipped (matches the composite
    /// strategy precedent in the broader codebase).
    /// </summary>
    [Export] public GCol.Array<FollowModifier3D>? Modifiers { get; set; }

    /// <summary>
    /// The fastest the follow drives its follower, after the modifiers. Zero sets no limit. A follower that something
    /// else already moves faster keeps that speed, and the follow only turns it, except inside Arrive Radius, where all
    /// of its speed, a fall or a shove included, is held down.
    /// </summary>
    [Export(PropertyHint.Range, "0.0,100.0,0.1,or_greater,suffix:u/s")]
    public float MaxSpeed { get; set; }

    /// <summary>
    /// Inside this distance all of the follower's speed, a fall or a shove included, is held to a share of Max Speed
    /// that shrinks with the distance left, so it settles on the target and does not swing past it. Zero never slows.
    /// It needs a Max Speed.
    /// </summary>
    [Export(PropertyHint.Range, "0.0,20.0,0.01,or_greater,suffix:m")]
    public float ArriveRadius { get; set; }

    public virtual string[] GetResourceConfigurationWarnings()
        => ArriveRadius > 0f && !(MaxSpeed > 0f)
            ? ["'Arrive Radius' is set but 'Max Speed' is zero, so the follower is never slowed."]
            : [];

    /// <summary>
    /// Factory — produces a fresh per-follower runtime state. Called once
    /// when the consumer begins tracking a new follower. Default
    /// implementation returns a zero-initialized struct; override only if
    /// a non-zero seed is needed.
    /// </summary>
    public virtual FollowState3D CreateState() => default;

    /// <summary>
    /// Base motion contribution — the impulse this strategy wants to apply
    /// to the follower this frame, absent any modifiers.
    /// </summary>
    /// <param name="state">Mutable runtime state for this follower; the
    /// strategy may read and write fields (e.g., advance phase, cache distance).</param>
    /// <param name="followerPosition">World-space position of the thing being pulled.</param>
    /// <param name="targetPosition">World-space position of the pull target.</param>
    /// <param name="followerVelocity">Current velocity of the follower
    /// (strategies may use this to damp near the target or to
    /// cap acceleration).</param>
    /// <param name="delta">Physics-tick delta in seconds.</param>
    /// <returns>The velocity delta to apply this frame. Units: consumer-defined;
    /// typically treated as a one-shot velocity additive dispatched through an
    /// impulse pipeline.</returns>
    public abstract Vector3 ComputeImpulse(
        ref FollowState3D state,
        Vector3 followerPosition,
        Vector3 targetPosition,
        Vector3 followerVelocity,
        float delta);

    /// <summary>
    /// Convenience: computes the base impulse, applies every non-null
    /// <see cref="Modifiers"/> entry in declared order, and then holds the result to <see cref="MaxSpeed"/> and
    /// <see cref="ArriveRadius"/>. Consumers call this one:
    /// <see cref="ComputeImpulse"/> alone applies no modifier and no speed limit.
    /// </summary>
    public Vector3 ComputeAndModifyImpulse(
        ref FollowState3D state,
        Vector3 followerPosition,
        Vector3 targetPosition,
        Vector3 followerVelocity,
        float delta)
    {
        var impulse = ComputeImpulse(ref state, followerPosition, targetPosition, followerVelocity, delta);
        if (Modifiers != null)
        {
            foreach (var mod in Modifiers)
            {
                if (mod == null) { continue; }
                impulse = mod.ModifyImpulse(impulse, ref state, followerVelocity, delta);
            }
        }
        return LimitSpeed(impulse, followerVelocity, followerPosition.DistanceTo(targetPosition));
    }

    private Vector3 LimitSpeed(Vector3 impulse, Vector3 velocity, float distance)
    {
        if (!(MaxSpeed > 0f)) { return impulse; }

        var limit = distance < ArriveRadius
            ? MaxSpeed * distance / ArriveRadius
            : Mathf.Max(MaxSpeed, velocity.Length());
        var resulting = velocity + impulse;
        return resulting.Length() > limit ? resulting.LimitLength(limit) - velocity : impulse;
    }
}
