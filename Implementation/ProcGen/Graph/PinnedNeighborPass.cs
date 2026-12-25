namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>
///     Attaches every pin's <see cref="PinnedPlacement.RequiredNeighbors" /> to its main-path room as dead-end pockets
///     (<see cref="EdgeProvenanceKind.PinnedNeighbor" />). It runs as soon as the main path is laid, so the required rooms
///     claim the pinned room's spare doors before any decoration can.
/// </summary>
internal sealed class PinnedNeighborPass
{
    private readonly RoomDraw _draw;
    private readonly PartialGraph _graph;
    private readonly ILayoutSession _layout;

    private readonly int _budgetMax;

    internal PinnedNeighborPass(RoomDraw draw, PartialGraph graph, ILayoutSession layout, int budgetMax)
    {
        this._budgetMax = budgetMax;
        this._draw = draw;
        this._graph = graph;
        this._layout = layout;
    }

    /// <summary>
    ///     False when a required room found no door, or no door beside which the layout had a place for it; why is in
    ///     <paramref name="cause" />.
    /// </summary>
    internal bool Attach(SpinePass mainPath, out Violation cause)
    {
        cause = default;
        var rules = new RoomRules("pinned", Array.Empty<SlotConstraint>(), Array.Empty<SlotWeight>(), MinDoors: 1);
        foreach ((int index, PinnedPlacement pin) in mainPath.Pins.OrderBy(entry => entry.Key))
        {
            foreach (INodeTemplate neighbor in pin.RequiredNeighborTemplates)
            {
                string? why = this._graph.NodeCount >= this._budgetMax
                    ? $"would pass the Room Budget ({this._budgetMax})"
                    : this.AttachBeside(mainPath.Rooms[index], neighbor, index, rules);
                if (why != null)
                {
                    cause = new Violation(
                        ViolationKind.PinUnsatisfiable, Severity.Fatal,
                        $"required neighbor '{neighbor.TemplateId}' of the pin at main-path index {index} {why}.");
                    return false;
                }
            }
        }

        return true;
    }

    // Null once the neighbor is attached and laid. A door the layout has no place beside is left out, and the next tried.
    private string? AttachBeside(GraphNode host, INodeTemplate neighbor, int index, in RoomRules rules)
    {
        var refused = new RefusedPairs();
        while (true)
        {
            int ordinal = this._draw.Ordinal;
            PartialGraph.GraphCheckpoint checkpoint = this._graph.Checkpoint();
            JoinedRoom? joined = this._draw.Join(
                this._draw.OpenDoors(host), rules, new EdgeProvenance(EdgeProvenanceKind.PinnedNeighbor, index), refused,
                forced: neighbor);
            if (joined == null)
            {
                return refused.Count > 0 ? "has no place beside the pinned room" : "fits no free door of the pinned room";
            }

            EmbedFailure? failure = this._layout.Lay(this._graph.ToFloorGraph());
            if (failure == null)
            {
                return null;
            }

            this._graph.RollbackTo(checkpoint);
            this._draw.Ordinal = ordinal;
            refused.Add(joined.Value.From!, neighbor);
        }
    }
}
