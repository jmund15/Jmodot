namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     The side paths. Each leaves a room of the main path or of a loop and grows as a small tree of dead ends; none
///     leaves another side path or a required neighbour.
/// </summary>
internal sealed class BranchPass
{
    // Places the layout may refuse one room before that room is given up.
    private const int TriesPerRoom = 8;

    private readonly RoomDraw _draw;
    private readonly PartialGraph _graph;
    private readonly ILayoutSession _layout;
    private readonly FloorDice _dice;
    private readonly int _budgetMax;

    // A (door, room) pair the layout refused. Rooms are only added to a layout, so it stays refused.
    private readonly RefusedPairs _refused = new();

    internal BranchPass(RoomDraw draw, PartialGraph graph, ILayoutSession layout, FloorDice dice, int budgetMax)
    {
        this._draw = draw;
        this._graph = graph;
        this._layout = layout;
        this._dice = dice;
        this._budgetMax = budgetMax;
    }

    /// <summary>Grows the side paths <paramref name="spec" /> asks for, and says how many of them got a room.</summary>
    internal int Lay(BranchSpec spec)
    {
        int count = this._dice.Count(spec.Count, fallback: 0, "branch", "count");
        List<GraphNode> hosts = this.Hosts();
        int grown = 0;
        for (int branch = 0; branch < count; branch++)
        {
            int depth = this._dice.Count(spec.Depth, fallback: 1, "branch", $"depth{GraphGenerator.Sep}{branch}");
            if (depth <= 0)
            {
                continue;
            }

            var rules = new RoomRules("branch", spec.EffectiveConstraints, spec.EffectiveWeights, MinDoors: 1);
            var madeBy = new EdgeProvenance(EdgeProvenanceKind.Branch, branch);
            int before = this._graph.NodeCount;

            // The rooms that leave the host: the host is drawn for the first, and the others leave the same one.
            GraphNode? host = null;
            int fanOut = this.FanOut(spec, branch.ToString());
            for (int child = 0; child < fanOut; child++)
            {
                if (this.Place(tried => host == null ? this.DrawHost(hosts, rules, madeBy, tried) : this.ClearDoors(host), rules, madeBy)
                    is not { From: { } door, Room: var room })
                {
                    break;
                }

                host = (GraphNode)door.Node;
                this.Grow(spec, room, depth - 1, rules, madeBy);
            }

            if (this._graph.NodeCount > before)
            {
                grown++;
            }
        }

        return grown;
    }

    private void Grow(BranchSpec spec, GraphNode parent, int depth, in RoomRules rules, EdgeProvenance madeBy)
    {
        if (depth <= 0)
        {
            return;
        }

        int fanOut = this.FanOut(spec, parent.Id);
        for (int child = 0; child < fanOut; child++)
        {
            if (this.Place(_ => this.ClearDoors(parent), rules, madeBy) is not { Room: var room })
            {
                return;
            }

            this.Grow(spec, room, depth - 1, rules, madeBy);
        }
    }

    // Draws a room for one of the doors on offer until the layout has a place for it. A pair it refuses leaves the draw.
    private JoinedRoom? Place(Func<int, IReadOnlyList<PortSlot>> doorsOfTry, in RoomRules rules, EdgeProvenance madeBy)
    {
        for (int tried = 0; tried < TriesPerRoom && this._graph.NodeCount < this._budgetMax; tried++)
        {
            int ordinal = this._draw.Ordinal;
            PartialGraph.GraphCheckpoint checkpoint = this._graph.Checkpoint();
            if (this._draw.Join(doorsOfTry(tried), rules, madeBy, this._refused) is not { } joined)
            {
                return null;
            }

            if (this._layout.Lay(this._graph.ToFloorGraph()) == null)
            {
                return joined;
            }

            this._graph.RollbackTo(checkpoint);
            this._draw.Ordinal = ordinal;
            this._refused.Add(joined.From!, joined.Room.Template);
        }

        return null;
    }

    // Every room there is when the side paths start, less the required neighbours, which are dead ends.
    private List<GraphNode> Hosts()
    {
        var closed = this._graph.Edges
            .Where(edge => edge.Provenance.Kind == EdgeProvenanceKind.PinnedNeighbor)
            .Select(edge => edge.To.Id)
            .ToHashSet();
        return this._graph.Nodes.Where(room => !closed.Contains(room.Id)).ToList();
    }

    // The host is drawn before any weight is read: a door evenly over all clear doors, so a room with twice the clear
    // doors is twice as likely. A door the rules give no room leaves the draw and costs no try.
    private IReadOnlyList<PortSlot> DrawHost(
        IReadOnlyList<GraphNode> hosts, in RoomRules rules, EdgeProvenance madeBy, int tried)
    {
        List<PortSlot> doors = hosts.SelectMany(this.ClearDoors).ToList();
        var rng = this._dice.Stream("branch", "host", this._draw.Ordinal.ToString(), tried.ToString());
        while (doors.Count > 0)
        {
            PortSlot door = doors[(int)rng.GetRndLong(doors.Count)];
            if (this._draw.Offers(door, rules, madeBy.Kind, this._refused))
            {
                return this.ClearDoors((GraphNode)door.Node);
            }

            doors.Remove(door);
        }

        return Array.Empty<PortSlot>();
    }

    private List<PortSlot> ClearDoors(GraphNode room)
        => this._draw.OpenDoors(room).Where(door => this._layout.IsDoorClear(room.Id, door.Port.Name)).ToList();

    // At least one: a fan-out of 0 would leave a side path the floor asked for without a room.
    private int FanOut(BranchSpec spec, string of)
        => Math.Max(1, this._dice.Count(spec.FanOut, fallback: 1, "branch", $"fanout{GraphGenerator.Sep}{of}"));
}
