namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Core.Shared;

/// <summary>What one pass asks of the rooms it draws.</summary>
/// <param name="Stream">The seed stream of the pass, which also heads its node ids.</param>
/// <param name="Constraints">The pass's own hard rules, beside the config's global ones.</param>
/// <param name="Weights">The pass's own biases, beside the config's global ones.</param>
/// <param name="MinDoors">The fewest doors a drawn room may have.</param>
internal readonly record struct RoomRules(
    string Stream, IReadOnlyList<SlotConstraint> Constraints, IReadOnlyList<SlotWeight> Weights, int MinDoors);

/// <summary>
///     A room that joined the floor, the door it was joined at and the door of its own it was entered by; no doors for the
///     first room of the floor.
/// </summary>
internal readonly record struct JoinedRoom(GraphNode Room, PortSlot? From, IGraphPort? Entry);

/// <summary>
///     Joins that are not drawn again: a door, a room, and the door that room would be entered by; and rooms that are not
///     drawn by any door.
/// </summary>
internal sealed class RefusedJoins
{
    private readonly HashSet<(StringName Door, INodeTemplate Room, IGraphPort Entry)> _joins = new();
    private readonly HashSet<INodeTemplate> _rooms;

    internal RefusedJoins(IEnumerable<INodeTemplate>? rooms = null) => this._rooms = rooms?.ToHashSet() ?? new();

    internal int Count => this._joins.Count;

    internal void Add(in JoinedRoom joined) => this._joins.Add((joined.From!.Id, joined.Room.Template, joined.Entry!));

    internal bool Contains(PortSlot door, INodeTemplate room, IGraphPort entry)
        => this._rooms.Contains(room) || this._joins.Contains((door.Id, room, entry));
}

/// <summary>
///     How a room joins the floor: the doors on offer and a pass's rules go in, one door and one room are drawn by
///     weight, then the door the room is entered by, and the room is added there. Also answers what the passes ask about
///     doors.
/// </summary>
internal sealed class RoomDraw
{
    private readonly ISkeletonConfig _config;
    private readonly PartialGraph _graph;
    private readonly FloorDice _dice;

    // In id order, so the order an author lists the pool in changes no floor.
    private IReadOnlyList<INodeTemplate>? _pool;

    // Read once, as the pool is: a config may build each list afresh on every read.
    private IReadOnlyList<SlotConstraint>? _globalConstraints;
    private IReadOnlyList<SlotWeight>? _globalWeights;

    internal RoomDraw(ISkeletonConfig config, PartialGraph graph, FloorDice dice)
    {
        this._config = config;
        this._graph = graph;
        this._dice = dice;
    }

    private IReadOnlyList<INodeTemplate> Pool
        => this._pool ??= this._config.TemplatePool.OrderBy(room => room.TemplateId.ToString(), StringComparer.Ordinal).ToList();

    private IReadOnlyList<SlotConstraint> GlobalConstraints => this._globalConstraints ??= this._config.GlobalConstraints;

    private IReadOnlyList<SlotWeight> GlobalWeights => this._globalWeights ??= this._config.GlobalWeights;

    /// <summary>
    ///     The number the next room's id and seed take. A caller that rolls rooms back sets it back too, so ids stay
    ///     those of the rooms that stayed.
    /// </summary>
    internal int Ordinal { get; set; }

    /// <summary>
    ///     Draws a room for one of <paramref name="doors" />, adds it and joins it there; with no door on offer it adds the
    ///     floor's first room, and nothing once the floor has one. Null when no join is allowed; one in
    ///     <paramref name="refused" /> is not. <paramref name="forced" /> is a room chosen for this place: it skips the
    ///     rules and the door minimum, and is entered by its first door that fits, or not at that place at all.
    ///     <paramref name="farDoor" /> is a door the room closes on: the door it is entered by leaves one that fits it, and
    ///     the rules judge the room beside it too.
    ///     <paramref name="nextRoom" /> is a room that comes right after this one: the room and the door it is entered by
    ///     leave it a door to join, unless no pair can, and then it is that next room which finds none.
    ///     <paramref name="locked" /> gates the new edge. <paramref name="attempt" /> gives a caller that draws the same
    ///     place again other seeds.
    /// </summary>
    internal JoinedRoom? Join(
        IReadOnlyList<PortSlot> doors, RoomRules rules, EdgeProvenance madeBy, RefusedJoins? refused = null,
        INodeTemplate? forced = null, PortSlot? farDoor = null, INodeTemplate? nextRoom = null, bool locked = false,
        int attempt = 0)
    {
        if (doors.Count == 0 && this._graph.NodeCount > 0)
        {
            return null; // only the floor's first room joins nothing
        }

        int ordinal = this.Ordinal++;
        var id = new StringName($"{rules.Stream}{GraphGenerator.Sep}{ordinal}");

        Choice? Draw(INodeTemplate? keptFor)
        {
            List<(Choice Item, long Weight)> choices = doors.Count == 0
                ? this.FirstRooms(rules, madeBy.Kind, forced, keptFor)
                : this.Pairs(doors, rules, madeBy.Kind, refused, forced, farDoor, keptFor);
            return this.Roll(choices, rules.Stream, id, ordinal, attempt);
        }

        Choice? choice = Draw(nextRoom) ?? (nextRoom == null ? null : Draw(null));
        if (choice is not { } drawn)
        {
            return null;
        }

        GraphNode room = this._graph.AddNode(id, drawn.Room);
        if (drawn.From is not { } from)
        {
            return new JoinedRoom(room, null, null);
        }

        IGraphPort entry = this.RollEntry(drawn.Entries, rules.Stream, id, ordinal, attempt);
        this._graph.Connect((GraphNode)from.Node, from.Port, room, entry, gated: locked, provenance: madeBy);
        return new JoinedRoom(room, from, entry);
    }

    /// <summary>Whether any room of the pool may join at this door, by the pass's rules.</summary>
    internal bool Offers(PortSlot door, RoomRules rules, EdgeProvenanceKind part, RefusedJoins refused)
        => this.Rooms(rules).Any(
            room => this.AllowedEntries(door, room, rules, part, refused, farDoor: null, nextRoom: null).Any());

    /// <summary>
    ///     First unused door on <paramref name="node" />, in template order, that fits <paramref name="door" />; any unused
    ///     door when there is none to fit. Null when none qualifies.
    /// </summary>
    internal IGraphPort? OpenDoor(GraphNode node, IGraphPort? door = null)
        => node.Template.Ports.FirstOrDefault(port => this.IsDoorOpen(node.Id, port.Name)
            && (door == null || PortCompatibility.Matches(door, port)));

    /// <summary>Every unused door on <paramref name="node" />, in template order.</summary>
    internal List<PortSlot> OpenDoors(GraphNode node)
        => node.Template.Ports.Where(port => this.IsDoorOpen(node.Id, port.Name))
            .Select(port => new PortSlot(node, port))
            .ToList();

    /// <summary>Whether no edge uses this door.</summary>
    internal bool IsDoorOpen(StringName nodeId, StringName portName)
    {
        foreach (GraphEdge e in this._graph.Edges)
        {
            if ((e.From.Id == nodeId && e.FromPort == portName) ||
                (e.To.Id == nodeId && e.ToPort == portName))
            {
                return false;
            }
        }

        return true;
    }

    // The pool rooms a pass may draw.
    private IEnumerable<INodeTemplate> Rooms(RoomRules rules) => this.Pool.Where(room => room.Ports.Count >= rules.MinDoors);

    // Every (door, room) pair on offer, weighed as its best way in, so a room with more doors is no likelier. A chosen
    // room takes the first door it may join.
    private List<(Choice Item, long Weight)> Pairs(
        IReadOnlyList<PortSlot> doors, RoomRules rules, EdgeProvenanceKind part, RefusedJoins? refused,
        INodeTemplate? forced, PortSlot? farDoor, INodeTemplate? nextRoom)
    {
        var choices = new List<(Choice Item, long Weight)>();
        foreach (PortSlot door in doors)
        {
            foreach (INodeTemplate room in forced != null ? new[] { forced } : this.Rooms(rules))
            {
                if (forced != null)
                {
                    if (FittingEntries(room, door, farDoor, nextRoom).FirstOrDefault() is { } front
                        && refused?.Contains(door, room, front) != true)
                    {
                        return new List<(Choice Item, long Weight)> { (new Choice(room, door, new[] { (front, 1L) }), 1L) };
                    }

                    continue;
                }

                List<(IGraphPort Item, long Weight)> entries = this
                    .AllowedEntries(door, room, rules, part, refused, farDoor, nextRoom)
                    .Select(entry => (entry, this.PlacementWeightProduct(
                        new Placement(door, entry, room, part) { OtherSlot = farDoor }, rules.Weights)))
                    .ToList();
                if (entries.Count > 0)
                {
                    choices.Add((new Choice(room, door, entries), entries.Max(entry => entry.Weight)));
                }
            }
        }

        return choices;
    }

    // The floor's first room joins nothing: the rules judge it with no door.
    private List<(Choice Item, long Weight)> FirstRooms(
        RoomRules rules, EdgeProvenanceKind part, INodeTemplate? forced, INodeTemplate? nextRoom)
    {
        bool StartsPath(INodeTemplate room) => room.Ports.Count > 0 && LeavesDoorFor(room, null, nextRoom);
        var choices = new List<(Choice Item, long Weight)>();
        if (forced != null)
        {
            if (StartsPath(forced))
            {
                choices.Add((new Choice(forced, null, NoEntries), 1L));
            }

            return choices;
        }

        foreach (INodeTemplate room in this.Rooms(rules).Where(StartsPath))
        {
            var placement = new Placement(null, null, room, part);
            if (this.PassesConstraints(placement, rules.Constraints))
            {
                choices.Add((new Choice(room, null, NoEntries), this.PlacementWeightProduct(placement, rules.Weights)));
            }
        }

        return choices;
    }

    // The doors of its own a room may be entered by at this door, by the pass's rules.
    private IEnumerable<IGraphPort> AllowedEntries(
        PortSlot door, INodeTemplate room, RoomRules rules, EdgeProvenanceKind part, RefusedJoins? refused, PortSlot? farDoor,
        INodeTemplate? nextRoom)
        => FittingEntries(room, door, farDoor, nextRoom).Where(entry =>
            refused?.Contains(door, room, entry) != true
            && this.PassesConstraints(new Placement(door, entry, room, part) { OtherSlot = farDoor }, rules.Constraints)
            && (farDoor == null || this.PassesAtFarDoor(farDoor, room, entry, door, rules, part)));

    // A room that closes on a far door neighbours that door's room too.
    private bool PassesAtFarDoor(
        PortSlot farDoor, INodeTemplate room, IGraphPort entry, PortSlot door, RoomRules rules, EdgeProvenanceKind part)
    {
        IGraphPort exit = room.Ports.First(
            port => !ReferenceEquals(port, entry) && PortCompatibility.Matches(port, farDoor.Port));
        return this.PassesConstraints(new Placement(farDoor, exit, room, part) { OtherSlot = door }, rules.Constraints);
    }

    // The room's doors, in template order, that fit `from` and still leave a door for what is known to come next.
    private static IEnumerable<IGraphPort> FittingEntries(
        INodeTemplate room, PortSlot from, PortSlot? farDoor, INodeTemplate? nextRoom)
        => room.Ports.Where(entry => PortCompatibility.Matches(from.Port, entry)
            && LeavesDoorFor(room, entry, nextRoom)
            && (farDoor == null || room.Ports.Any(
                exit => !ReferenceEquals(exit, entry) && PortCompatibility.Matches(exit, farDoor.Port))));

    private static bool LeavesDoorFor(INodeTemplate room, IGraphPort? entry, INodeTemplate? nextRoom)
        => nextRoom == null || room.Ports.Any(exit =>
            !ReferenceEquals(exit, entry) && nextRoom.Ports.Any(door => PortCompatibility.Matches(exit, door)));

    private bool PassesConstraints(in Placement placement, IReadOnlyList<SlotConstraint> constraints)
    {
        foreach (SlotConstraint c in this.GlobalConstraints.Concat(constraints))
        {
            if (c.RequiresMetrics && !this._graph.TryGetMetrics(out _))
            {
                continue; // metrics-required constraint inactive pre-Sink
            }

            if (!c.IsAdmissible(in placement, this._graph))
            {
                return false;
            }
        }

        return true;
    }

    // One pair is rolled by weight. With no authored weights every pair scores 1, so the draw is uniform over all open
    // doors. The seed label is content-addressed per node, so widening the table does not shift any other draw stream.
    private Choice? Roll(List<(Choice Item, long Weight)> choices, string pass, StringName nodeId, int ordinal, int attempt)
    {
        if (choices.Count == 0)
        {
            return null;
        }

        IRng rng = attempt == 0
            ? this._dice.Stream(pass, "pick", nodeId.ToString(), ordinal.ToString())
            : this._dice.Stream(pass, "pick", nodeId.ToString(), ordinal.ToString(), "try", attempt.ToString());
        long total = WeightedPick.TotalWeight(choices);
        return WeightedPick.Pick(choices, rng.GetRndLong(total));
    }

    // Its own stream, read only where there is a choice, so a room with one way in shifts no other draw.
    private IGraphPort RollEntry(
        IReadOnlyList<(IGraphPort Item, long Weight)> entries, string pass, StringName nodeId, int ordinal, int attempt)
    {
        if (entries.Count == 1)
        {
            return entries[0].Item;
        }

        IRng rng = this._dice.Stream(pass, "entry", nodeId.ToString(), ordinal.ToString(), "try", attempt.ToString());
        return WeightedPick.Pick(entries, rng.GetRndLong(WeightedPick.TotalWeight(entries)));
    }

    private long PlacementWeightProduct(in Placement placement, IReadOnlyList<SlotWeight> weights)
    {
        long product = 1;
        foreach (SlotWeight w in this.GlobalWeights.Concat(weights))
        {
            if (w.RequiresMetrics && !this._graph.TryGetMetrics(out _))
            {
                continue; // metrics snapshot not yet live (pre-Sink) — rule inactive
            }

            product *= w.Weight(in placement, this._graph);
        }

        // WeightedPick rejects a zero total, and a neutral weight is 1.
        return Math.Max(1L, product);
    }

    private static readonly (IGraphPort Item, long Weight)[] NoEntries = Array.Empty<(IGraphPort Item, long Weight)>();

    // A room to add, with the door it joins and the doors of its own it may join by; neither for the floor's first room.
    private readonly record struct Choice(
        INodeTemplate Room, PortSlot? From, IReadOnlyList<(IGraphPort Item, long Weight)> Entries);
}
