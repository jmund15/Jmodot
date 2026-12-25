namespace Jmodot.Core.Interaction;

using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Shared;

/// <summary>
/// An entity that can carry <see cref="IAttachmentRider"/>s and shake them off. Distinct from
/// <see cref="IHolder3D"/>, whose single <c>HeldNode</c> slot cannot express multi-occupancy against
/// a capacity budget: a host carries as many riders as their summed <see cref="IAttachmentRider.Footprint"/>
/// fits, never a rider count.
/// </summary>
public interface IAttachmentHost : IGodotNodeInterface
{
    /// <summary>Total footprint this host can carry at once.</summary>
    float Capacity { get; }

    /// <summary>Footprint currently consumed by attached riders.</summary>
    float UsedFootprint { get; }

    /// <summary>Live records for every attached rider, in attach order.</summary>
    IReadOnlyList<AttachmentRecord> Attachments { get; }

    /// <summary>
    /// The entity this host IS — the root whose transform anchors are expressed in and whose art the
    /// capacity rule measures, not the component node. Consumers that need the host's visual subtree
    /// (facing sources, art measurement) start here rather than walking up from the component, which
    /// has no children of its own.
    /// </summary>
    Node3D HostEntity { get; }

    /// <summary>
    /// Side-effect-free peek: could this host seat <paramref name="rider"/> on its CAPACITY axes right
    /// now? For committing callers that must decide before paying for an approach.
    /// <para>
    /// <b>Capacity axes only.</b> Deliberately excludes pose availability, anchor congestion, and the
    /// already-booked case (an already-booked rider answers false here while
    /// <see cref="TryReserve"/> stays idempotently true for it) — those are refusals a caller is
    /// expected to absorb at booking time, and folding them in here would suppress approaches that are
    /// designed to happen and fail. <see cref="Capacity"/> and <see cref="UsedFootprint"/> are raw
    /// facts, NOT a sufficient room test: only this peek applies the same footprint clamp and
    /// exact-fit tolerance the booking does.
    /// </para>
    /// </summary>
    bool HasRoomFor(IAttachmentRider rider);

    /// <summary>
    /// Reserve capacity for <paramref name="rider"/> and place its anchor, leaving the record
    /// <see cref="AttachmentPhase.Reserved"/>. Fails without side effects when the rider's footprint
    /// exceeds remaining capacity or no free anchor could be placed.
    /// <para>
    /// Booking is deliberately separate from arriving: the rider flies to the anchor it was given,
    /// and until <see cref="ConfirmAttach"/> it is not riding — it grips nothing and sheds nothing.
    /// </para>
    /// </summary>
    bool TryReserve(IAttachmentRider rider, out AttachmentRecord record);

    /// <summary>
    /// The reserved rider arrived: advance its record to <see cref="AttachmentPhase.Riding"/> and
    /// tell it the attachment is real. No-op + Warning for a rider this host holds no record for.
    /// </summary>
    void ConfirmAttach(IAttachmentRider rider);

    /// <summary>
    /// Release <paramref name="rider"/>'s record and its footprint. No-op when this host holds none.
    /// The cancel path for BOTH phases — an abandoned reservation is handed back through here.
    /// </summary>
    void Detach(IAttachmentRider rider, DetachCause cause);

    /// <summary>
    /// Spend <paramref name="request"/>'s force against RIDING grip and apply the resulting plan:
    /// damage the scope's set through each rider's hurtbox, then shed and fling the exhausted.
    /// Reserved records are excluded entirely — a rider still in flight grips nothing to spend force
    /// against, so a shed neither costs force on it nor cancels its reservation.
    /// </summary>
    ShedPlan ApplyShed(ShedRequest request);

    /// <summary>
    /// World-space position of <paramref name="rider"/>'s anchor this frame, for the rider to write
    /// its own position from. False when the rider is not attached to this host.
    /// </summary>
    bool TryGetAnchorWorldPosition(IAttachmentRider rider, out Vector3 worldPosition);

    /// <summary>
    /// The sorting offset a rider's <paramref name="art"/> needs this frame so this host's body is not drawn over it. 0 when
    /// the art already sorts with this host.
    /// </summary>
    float SortingLeadFor(SpriteBase3D art) => 0f;

    /// <summary>
    /// Route a rider's ride damage through this host's OWN hurtbox, so armour, reactions, interceptors
    /// and i-frames all run. The mirror of <see cref="IAttachmentRider.TryApplyShedDamage"/>: a hurtbox
    /// is resolved from its owning entity's blackboard, so each side applies inbound damage to itself
    /// rather than reaching across into the other's components.
    /// </summary>
    /// <returns>True when the hurtbox processed the hit; false when it rejected it or none exists.</returns>
    bool TryApplyRideDamage(IAttackPayload payload);

    /// <summary>
    /// Raised once per rider when <see cref="ConfirmAttach"/> advances its record to
    /// <see cref="AttachmentPhase.Riding"/>, after <see cref="IAttachmentRider.OnAttached"/> has run.
    /// Never raised for a reservation. Every raise is followed by exactly one <see cref="RiderDetached"/>
    /// for that rider; <see cref="RiderDetached"/> also fires for a reservation that never confirmed, so a
    /// subscriber ignores riders it never saw attach.
    /// </summary>
    event Action<IAttachmentRider> RiderAttached;

    /// <summary>Raised after a rider's record is released, whatever the cause.</summary>
    event Action<IAttachmentRider, DetachCause> RiderDetached;
}
