namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.Shared;

/// <summary>The main path: its rooms from entrance to exit, each joined to the one before it.</summary>
internal sealed class SpinePass
{
    private readonly ISkeletonConfig _config;
    private readonly FloorNeeds _needs;
    private readonly RoomDraw _draw;
    private readonly PartialGraph _graph;
    private readonly int _budgetMax;
    private readonly List<GraphNode> _rooms = new();

    internal SpinePass(ISkeletonConfig config, FloorNeeds needs, RoomDraw draw, PartialGraph graph, int budgetMax)
    {
        this._config = config;
        this._needs = needs;
        this._draw = draw;
        this._graph = graph;
        this._budgetMax = budgetMax;
    }

    /// <summary>The main-path rooms in order, once laid.</summary>
    internal IReadOnlyList<GraphNode> Rooms => this._rooms;

    /// <summary>The pin at each main-path index that has one, for the drawn length.</summary>
    internal IReadOnlyDictionary<int, PinnedPlacement> Pins { get; private set; } = new Dictionary<int, PinnedPlacement>();

    /// <summary>Draws a main path of <paramref name="length" /> rooms. False leaves why in <paramref name="cause" />.</summary>
    internal bool Lay(int length, out Violation cause)
    {
        cause = default;
        var rules = new RoomRules(
            "spine",
            this._config.Spine?.EffectiveConstraints ?? (IReadOnlyList<SlotConstraint>)Array.Empty<SlotConstraint>(),
            this._config.Spine?.EffectiveWeights ?? (IReadOnlyList<SlotWeight>)Array.Empty<SlotWeight>(),
            MinDoors: 1);
        Dictionary<int, PinnedPlacement> pins = this._needs.PinsAt(length);
        this.Pins = pins;

        // Each draw keeps the doors the loops to come will need, so the floor as drawn so far is asked first.
        var doorsSoFar = new List<int>(length);
        FloorSoFar soFar = this._needs.Start(length, this._needs.LoopsAtLeast) with { PathDoors = doorsSoFar };

        for (int i = 0; i < length; i++)
        {
            IReadOnlyList<PortSlot> doors = Array.Empty<PortSlot>();
            if (i > 0)
            {
                if (this._graph.NodeCount >= this._budgetMax)
                {
                    break; // live node-budget ceiling
                }

                // Every open door of the room before is on offer, so the door the path leaves by is seed-varying; a pinned room
                // takes the first that fits.
                doors = this._draw.OpenDoors(this._rooms[^1]);
                if (doors.Count == 0)
                {
                    break; // the room before has no spare door — stop the path here
                }
            }

            // Rooms between the ends need a door in and a door out; only an end may be a dead-end cap.
            int minDoors = Math.Max(i > 0 && i < length - 1 ? 2 : 1, this._needs.FewestDoors(soFar));
            INodeTemplate? forced = pins.GetValueOrDefault(i)?.AsNodeTemplate;

            // A pin may gate its own exit: the edge leaving the pinned room ships gated, blocking progression past the
            // set-piece until its door opens.
            JoinedRoom? joined = this._draw.Join(
                doors, rules with { MinDoors = minDoors }, new EdgeProvenance(EdgeProvenanceKind.Spine, 0),
                forced: forced, nextRoom: pins.GetValueOrDefault(i + 1)?.AsNodeTemplate,
                locked: pins.GetValueOrDefault(i - 1)?.GateExitEdge == true);
            if (joined == null)
            {
                cause = this.NoRoomAt(i, forced != null);
                return false;
            }

            GraphNode room = joined.Value.Room;
            if (i == 0)
            {
                this._graph.SetSource(room);
            }

            this._rooms.Add(room);
            doorsSoFar.Add(room.Template.Ports.Count);
        }

        // A truncated path (budget ceiling / door exhaustion) is an accepted degradation — unless it strands an authored
        // pin (the exit pin at the drawn tail included). Silent pin loss is never acceptable.
        foreach (int index in pins.Keys.OrderBy(k => k))
        {
            if (index >= this._rooms.Count)
            {
                cause = new Violation(
                    ViolationKind.PinUnsatisfiable, Severity.Fatal,
                    $"The main path stopped at {this._rooms.Count} rooms, before the pin at index {index}.");
                return false;
            }
        }

        // Degradation stays bounded by the authored range: a path below Length.Min breaks the structural contract.
        IntRange? range = this._config.Spine?.Length;
        if (range != null && this._rooms.Count < range.Min)
        {
            cause = new Violation(
                ViolationKind.SpineInfeasible, Severity.Fatal,
                $"The main path stopped at {this._rooms.Count} rooms, under the Spine 'Length' minimum ({range.Min}).");
            return false;
        }

        this._graph.SetSink(this._rooms[^1]);
        return true;
    }

    private Violation NoRoomAt(int index, bool pinned)
    {
        if (pinned)
        {
            return new Violation(
                ViolationKind.PinUnsatisfiable, Severity.Fatal,
                index == 0
                    ? "The room pinned as the entrance could not be placed."
                    : $"The room pinned at main-path index {index} could not be placed.");
        }

        return new Violation(
            ViolationKind.SpineInfeasible, Severity.Fatal,
            index == 0 ? "No room is allowed as the entrance." : $"No room is allowed at main-path index {index}.");
    }
}
