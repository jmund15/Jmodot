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

/// <summary>A room that joined the floor, and the door it was joined at; no door for the first room of the floor.</summary>
internal readonly record struct JoinedRoom(GraphNode Room, PortSlot? From);

/// <summary>The (door, room) pairs a layout had no place for, which a pass does not draw again.</summary>
internal sealed class RefusedPairs
{
    private readonly HashSet<(StringName Door, INodeTemplate Room)> _pairs = new();

    internal int Count => this._pairs.Count;

    internal void Add(PortSlot door, INodeTemplate room) => this._pairs.Add((door.Id, room));

    internal bool Contains(PortSlot door, INodeTemplate room) => this._pairs.Contains((door.Id, room));
}

/// <summary>
///     How a room joins the floor: the doors on offer and a pass's rules go in, one door and one room are drawn by
///     weight, and the room is added there. Also answers what the passes ask about doors and rules.
/// </summary>
internal sealed class RoomDraw
{
    private readonly ISkeletonConfig _config;
    private readonly PartialGraph _graph;
    private readonly FloorDice _dice;

    internal RoomDraw(ISkeletonConfig config, PartialGraph graph, FloorDice dice)
    {
        this._config = config;
        this._graph = graph;
        this._dice = dice;
    }

    /// <summary>
    ///     The number the next room's id and seed take. A caller that rolls rooms back sets it back too, so ids stay
    ///     those of the rooms that stayed.
    /// </summary>
    internal int Ordinal { get; set; }

    /// <summary>
    ///     Draws a room for one of <paramref name="doors" />, adds it and joins it there; with no door on offer it adds the
    ///     floor's first room, and nothing once the floor has one. Null when no pair is allowed. <paramref name="forced" /> is a room chosen for this place: it
    ///     skips the rules and the door minimum, but its door must fit. <paramref name="nextRoom" /> is a room that comes
    ///     right after this one: the room and the door it is entered by leave it a door to join, unless no pair can, and
    ///     then it is that next room which finds none. <paramref name="locked" /> gates the new edge.
    /// </summary>
    internal JoinedRoom? Join(
        IReadOnlyList<PortSlot> doors, RoomRules rules, EdgeProvenance madeBy, RefusedPairs? refused = null,
        INodeTemplate? forced = null, INodeTemplate? nextRoom = null, bool locked = false)
    {
        if (doors.Count == 0 && this._graph.NodeCount > 0)
        {
            return null; // only the floor's first room joins nothing
        }

        int ordinal = this.Ordinal++;
        var id = new StringName($"{rules.Stream}{GraphGenerator.Sep}{ordinal}");

        INodeTemplate? keptFor = nextRoom;
        bool first = doors.Count == 0;
        bool StartsPath(INodeTemplate room) => LeavesDoorFor(room, null, keptFor);
        IGraphPort? EntryAt(INodeTemplate room, PortSlot door)
            => refused?.Contains(door, room) == true ? null : EntryDoor(room, door.Port, keptFor);

        (INodeTemplate?, PortSlot?) Pick()
            => this.SelectTemplate(
                id, doors, door: null, rules.Weights, rules.Constraints, rules.Stream, ordinal, madeBy.Kind, forced,
                TemplateRole.Body, rules.MinDoors, admits: first ? StartsPath : null, entryAt: EntryAt, firstRoom: first);

        (INodeTemplate? template, PortSlot? from) = Pick();
        if (template == null && keptFor != null)
        {
            keptFor = null;
            (template, from) = Pick();
        }

        if (template == null)
        {
            return null;
        }

        GraphNode room = this._graph.AddNode(id, template);
        if (from != null)
        {
            this._graph.Connect(
                (GraphNode)from.Node, from.Port, room, EntryAt(template, from)!,
                gated: locked, provenance: madeBy);
        }

        return new JoinedRoom(room, from);
    }

    /// <summary>
    ///     Resolves a (template, slot) pair for <paramref name="nodeId" />. A forced template (a pin) overrides free
    ///     selection, pairing with the first slot it may join (or none when there is no slot). Otherwise one weighted draw
    ///     picks a <c>(slot, template)</c> pair over the cross-product. Returns <c>(null, null)</c> when no pair is
    ///     admissible. Does not touch the graph.
    /// </summary>
    /// <param name="entryAt">The door a room would be entered by at a slot, or null when it may not join there.</param>
    /// <param name="admits">The caller's own test, asked of every candidate.</param>
    /// <param name="firstRoom">
    ///     The floor's first room, which the rules judge with no slot. A draw with no slot is otherwise a route room, whose
    ///     caller judges it through <paramref name="admits" />.
    /// </param>
    internal (INodeTemplate?, PortSlot?) SelectTemplate(
        StringName nodeId, IReadOnlyList<PortSlot> anchors, IGraphPort? door,
        IReadOnlyList<SlotWeight> weights, IReadOnlyList<SlotConstraint> constraints,
        string passKey, int ordinal, EdgeProvenanceKind part,
        INodeTemplate? forced = null, TemplateRole pref = TemplateRole.Body, int minPorts = 1,
        Func<INodeTemplate, bool>? admits = null, Func<INodeTemplate, PortSlot, IGraphPort?>? entryAt = null,
        bool firstRoom = false)
    {
        entryAt ??= (room, slot) => FirstFittingPort(room, slot.Port);
        bool Fits(INodeTemplate room) => FirstFittingPort(room, door) != null && (admits?.Invoke(room) ?? true);

        if (forced != null)
        {
            // Authored intent overrides the constraint and door-count filters; it still needs a door that fits what it
            // joins.
            if (anchors.Count > 0)
            {
                PortSlot? slot = anchors.FirstOrDefault(anchor => entryAt(forced, anchor) != null);
                return slot == null ? (null, null) : (forced, slot);
            }

            return Fits(forced) ? (forced, (PortSlot?)null) : (null, null);
        }

        // Candidates are filtered by minPorts and the caller's own test; per-slot door fit and the per-(slot, template)
        // constraints are applied inside the joint draw, because a template admissible for one slot need not be for
        // another. With no anchors (the first room, a route room) the caller's door filters instead.
        List<INodeTemplate> candidates = GraphGenerator.OrderByRolePreference(
            this._config.TemplatePool
                .Where(t => t.Ports.Count >= minPorts)
                .Where(t => anchors.Count > 0 || Fits(t))
                .ToList(),
            pref).ToList();

        var choices = new List<((INodeTemplate Template, PortSlot? Slot) Item, long Weight)>();
        if (anchors.Count == 0)
        {
            foreach (INodeTemplate t in candidates)
            {
                if (!firstRoom)
                {
                    choices.Add(((t, (PortSlot?)null), 1L));
                    continue;
                }

                var placement = new Placement(null, null, t, part);
                if (this.PassesConstraints(placement, constraints))
                {
                    choices.Add(((t, (PortSlot?)null), this.PlacementWeightProduct(placement, weights)));
                }
            }
        }
        else
        {
            foreach (PortSlot slot in anchors)
            {
                foreach (INodeTemplate t in candidates)
                {
                    if (entryAt(t, slot) is not { } entry)
                    {
                        continue;
                    }

                    var placement = new Placement(slot, entry, t, part);
                    if (this.PassesConstraints(placement, constraints))
                    {
                        choices.Add(((t, slot), this.PlacementWeightProduct(placement, weights)));
                    }
                }
            }
        }

        return this.Roll(choices, passKey, nodeId, ordinal);
    }

    /// <summary>Whether any room of the pool may join at this door, by the pass's rules.</summary>
    internal bool Offers(PortSlot door, RoomRules rules, EdgeProvenanceKind part, RefusedPairs refused)
        => this._config.TemplatePool.Any(room => room.Ports.Count >= rules.MinDoors
            && !refused.Contains(door, room)
            && EntryDoor(room, door.Port, nextRoom: null) is { } entry
            && this.PassesConstraints(new Placement(door, entry, room, part), rules.Constraints));

    internal bool PassesConstraints(in Placement placement, IReadOnlyList<SlotConstraint> constraints)
    {
        foreach (SlotConstraint c in this._config.GlobalConstraints.Concat(constraints))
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

    /// <summary>The template's first door that fits the given one; its first door when there is none to fit.</summary>
    internal static IGraphPort? FirstFittingPort(INodeTemplate template, IGraphPort? door)
        => template.Ports.FirstOrDefault(port => door == null || PortCompatibility.Matches(door, port));

    // The door a room is entered by from `from`: the first that fits and still leaves a door for the next room.
    private static IGraphPort? EntryDoor(INodeTemplate room, IGraphPort from, INodeTemplate? nextRoom)
        => room.Ports.FirstOrDefault(entry => PortCompatibility.Matches(from, entry) && LeavesDoorFor(room, entry, nextRoom));

    private static bool LeavesDoorFor(INodeTemplate room, IGraphPort? entry, INodeTemplate? nextRoom)
        => nextRoom == null || room.Ports.Any(exit =>
            !ReferenceEquals(exit, entry) && nextRoom.Ports.Any(door => PortCompatibility.Matches(exit, door)));

    // One pair is rolled by weight. With no authored weights every pair scores 1, so the draw is uniform over all open
    // doors. The seed label is content-addressed per node, so widening the table does not shift any other draw stream.
    private (INodeTemplate?, PortSlot?) Roll(
        List<((INodeTemplate Template, PortSlot? Slot) Item, long Weight)> choices,
        string passKey, StringName nodeId, int ordinal)
    {
        if (choices.Count == 0)
        {
            return (null, null);
        }

        var rng = this._dice.Stream(passKey, "pick", nodeId.ToString(), ordinal.ToString());
        long total = WeightedPick.TotalWeight(choices);
        long roll = rng.GetRndLong(total);
        return WeightedPick.Pick(choices, roll);
    }

    private long PlacementWeightProduct(in Placement placement, IReadOnlyList<SlotWeight> weights)
    {
        long product = 1;
        foreach (SlotWeight w in this._config.GlobalWeights.Concat(weights))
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
}
