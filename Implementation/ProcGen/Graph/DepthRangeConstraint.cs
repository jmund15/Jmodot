namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.Shared;

/// <summary>
///     HARD filter admitting a candidate only when the placed node's depth — its anchor's
///     <c>DistanceFromSource</c> plus one hop (the new node attaches one hop downstream), the shorter one for a room
///     with two ways in — falls within an inclusive <see cref="IntRange" />. Engine-side, pure topology (no project types).
///     Abstains (admits) when metrics are unavailable (pre-Sink spine pass) or the range is
///     unassigned; a <c>Min</c>/<c>Max</c> of <c>&lt;= 0</c> disables that bound, so a resave-to-0
///     degrades permissive rather than rejecting everything.
/// </summary>
[GlobalClass, Tool]
public sealed partial class DepthRangeConstraint : SlotConstraint
{
    /// <summary>
    ///     Inclusive depth window for side-path rooms and loop rooms; the main path ignores it, having a room at every
    ///     depth. A loop's last room has two ways in and counts by the shorter one.
    ///     Unassigned (null) disables the rule entirely; a bound of <c>&lt;= 0</c> removes that side of the window (no
    ///     floor / no ceiling).
    /// </summary>
    [Export] public IntRange? Range { get; set; }

    public override bool RequiresMetrics => true;

    public override bool IsAdmissible(in Placement p, IGraphView g)
    {
        if (this.Range == null)
        {
            return true;
        }

        if (p.Slot is not { } slot || !g.TryGetMetrics(out var metrics))
        {
            return true;
        }

        int depth = metrics.DistanceFromSource(slot.AnchorNode);
        if (p.OtherSlot is { } other)
        {
            depth = Math.Min(depth, metrics.DistanceFromSource(other.AnchorNode));
        }

        depth++;

        if (this.Range.Min > 0 && depth < this.Range.Min)
        {
            return false;
        }

        if (this.Range.Max > 0 && depth > this.Range.Max)
        {
            return false;
        }

        return true;
    }
}
