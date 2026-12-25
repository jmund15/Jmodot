namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Jmodot.Core.ProcGen.Graph;

/// <summary>The order the search places rooms in: each beside one already there, blocks before the rest of the tree.</summary>
internal static class PlacementOrder
{
    internal static IEnumerable<GraphBlock> OrderBlocks(IReadOnlyList<GraphBlock> blocks)
    {
        return blocks
            .OrderByDescending(b => b.Edges.Count)
            .ThenBy(b => Fnv1A64(string.Join(string.Empty, b.Nodes.Select(n => n.Id.ToString()).OrderBy(s => s, StringComparer.Ordinal))));
    }

    // Every unplaced room, in the order the search places them: each beside a room that is placed or listed before it
    // (a piece of the graph that nothing connects to starts over). A block comes whole, as soon as a placed room is in
    // it; the rooms that lead to the next block come before the rest of the tree.
    internal static List<StringName> Search(
        IFloorGraph topology, List<GraphBlock> blocks, Dictionary<StringName, NodeInfo> infos, SearchState state)
    {
        var placed = state.Poses.Keys.ToHashSet();
        var pending = blocks.ToList();
        var order = new List<StringName>();
        while (placed.Count < topology.Nodes.Count)
        {
            pending.RemoveAll(b => b.Nodes.All(n => placed.Contains(n.Id)));
            GraphBlock? block = pending.FirstOrDefault(b => placed.Count == 0 || b.Nodes.Any(n => placed.Contains(n.Id)));
            List<StringName> rooms = block != null
                ? BlockPlacementOrder(block, placed)
                : new List<StringName> { NextTreeRoom(topology, pending.FirstOrDefault(), infos, placed) };
            order.AddRange(rooms);
            placed.UnionWith(rooms);
        }

        return order;
    }

    private static StringName NextTreeRoom(
        IFloorGraph topology, GraphBlock? nextBlock, Dictionary<StringName, NodeInfo> infos, IReadOnlySet<StringName> placed)
    {
        if (nextBlock != null && FirstRoomToward(nextBlock, infos, placed) is { } step)
        {
            return step;
        }

        IGraphEdge? frontier = topology.Edges.FirstOrDefault(e => placed.Contains(e.From.Id) != placed.Contains(e.To.Id));
        if (frontier != null)
        {
            return placed.Contains(frontier.From.Id) ? frontier.To.Id : frontier.From.Id;
        }

        return topology.Source != null && !placed.Contains(topology.Source.Id)
            ? topology.Source.Id
            : topology.Nodes.First(n => !placed.Contains(n.Id)).Id;
    }

    // The room beside a placed one on the shortest way to the block; null when nothing connects them.
    private static StringName? FirstRoomToward(
        GraphBlock block, Dictionary<StringName, NodeInfo> infos, IReadOnlySet<StringName> placed)
    {
        var queue = new Queue<StringName>(block.Nodes.Select(n => n.Id));
        var seen = queue.ToHashSet();
        while (queue.Count > 0)
        {
            StringName room = queue.Dequeue();
            foreach (IGraphEdge edge in infos[room].Edges)
            {
                StringName other = NodeInfo.OtherEnd(edge, room);
                if (placed.Contains(other))
                {
                    return room;
                }

                if (seen.Add(other))
                {
                    queue.Enqueue(other);
                }
            }
        }

        return null;
    }

    /// <summary>
    ///     Cycle-grouped placement order of the block's rooms that are not in <paramref name="placed" />: walk each
    ///     constituent cycle as a ring, rotated to begin at an already-ordered node, so every route's CLOSING node meets
    ///     its closure conflict immediately after the route's own decisions — which keeps the backjump local to the
    ///     branch that caused the conflict instead of churning unrelated routes. A cycle that touches no ordered or
    ///     placed node waits until one does. A run of unplaced ring nodes between placed ones is ordered ends-inward
    ///     (see <see cref="EndsInward" />), so the meeting gap of the run is the last thing closed. A ring with no
    ///     placed node keeps the ring-walk order.
    /// </summary>
    internal static List<StringName> BlockPlacementOrder(GraphBlock block, IReadOnlySet<StringName> placed)
    {
        StringName start = block.Nodes
            .Select(n => n.Id)
            .FirstOrDefault(placed.Contains)
            ?? block.Nodes
                .OrderByDescending(n => block.Edges.Count(e => e.From.Id == n.Id || e.To.Id == n.Id))
                .ThenBy(n => Fnv1A64(n.Id.ToString()))
                .ThenBy(n => n.Id.ToString(), StringComparer.Ordinal)
                .First()
                .Id;

        var order = new List<StringName>();
        var seen = new HashSet<StringName>();

        void Append(StringName id)
        {
            if (seen.Add(id))
            {
                order.Add(id);
            }
        }

        Append(start);
        var waiting = block.Cycles.Select(cycle => (Cycle: cycle, Ring: BlockExtractor.CycleNodeRing(cycle))).ToList();
        while (waiting.Count > 0)
        {
            int next = Math.Max(0, waiting.FindIndex(w => w.Ring.Any(id => seen.Contains(id) || placed.Contains(id))));
            (IReadOnlyList<IGraphEdge> cycle, List<StringName> ring) = waiting[next];
            waiting.RemoveAt(next);

            int anchorIndex = ring.FindIndex(seen.Contains);
            if (anchorIndex < 0)
            {
                anchorIndex = 0;
            }

            var rotated = new List<StringName>(ring.Count);
            for (int i = 0; i < ring.Count; i++)
            {
                rotated.Add(ring[(anchorIndex + i) % ring.Count]);
            }

            foreach (StringName id in EndsInward(rotated, cycle, placed))
            {
                Append(id);
            }
        }

        foreach (IGraphNode node in block.Nodes)
        {
            Append(node.Id);
        }

        return order.Where(id => !placed.Contains(id)).ToList();
    }

    /// <summary>
    ///     Reorders each maximal run of unplaced nodes in <paramref name="ring" /> that has a placed node on both
    ///     sides (the same node may flank both) so the run is placed ends-inward: the end whose cycle edge points
    ///     <c>To</c> its placed neighbour (the rejoin side) first, then the opposite end, then alternating toward
    ///     the middle. When both ends or neither point <c>To</c> their neighbour, the end the ring walk reaches last
    ///     is the rejoin side. A run is emitted where its first member sits in the ring; a ring with no placed node
    ///     is returned unchanged.
    /// </summary>
    private static List<StringName> EndsInward(
        List<StringName> ring, IReadOnlyList<IGraphEdge> cycle, IReadOnlySet<StringName> placed)
    {
        int firstPlaced = ring.FindIndex(placed.Contains);
        if (firstPlaced < 0)
        {
            return ring;
        }

        var runOf = new Dictionary<StringName, List<StringName>>();
        StringName leftPlaced = ring[firstPlaced];
        var run = new List<StringName>();
        for (int step = 1; step <= ring.Count; step++)
        {
            StringName id = ring[(firstPlaced + step) % ring.Count];
            if (!placed.Contains(id))
            {
                run.Add(id);
                continue;
            }

            if (run.Count > 0)
            {
                List<StringName> sequence = OrderRunEndsInward(run, leftPlaced, id, cycle);
                foreach (StringName member in run)
                {
                    runOf[member] = sequence;
                }

                run = new List<StringName>();
            }

            leftPlaced = id;
        }

        var result = new List<StringName>(ring.Count);
        var emitted = new HashSet<List<StringName>>();
        foreach (StringName id in ring)
        {
            if (!runOf.TryGetValue(id, out List<StringName>? sequence))
            {
                result.Add(id);
            }
            else if (emitted.Add(sequence))
            {
                result.AddRange(sequence);
            }
        }

        return result;
    }

    private static List<StringName> OrderRunEndsInward(List<StringName> run, StringName leftPlaced, StringName rightPlaced, IReadOnlyList<IGraphEdge> cycle)
    {
        bool firstPointsTo = cycle.Any(e => e.From.Id == run[0] && e.To.Id == leftPlaced);
        bool lastPointsTo = cycle.Any(e => e.From.Id == run[^1] && e.To.Id == rightPlaced);
        bool rejoinIsFirst = firstPointsTo && !lastPointsTo;

        var sequence = new List<StringName>(run.Count);
        int low = 0;
        int high = run.Count - 1;
        bool takeRejoin = true;
        while (low <= high)
        {
            bool takeFirst = takeRejoin == rejoinIsFirst;
            sequence.Add(takeFirst ? run[low++] : run[high--]);
            takeRejoin = !takeRejoin;
        }

        return sequence;
    }

    internal static ulong Fnv1A64(string value)
    {
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offset;
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            hash ^= b;
            hash *= prime;
        }

        return hash;
    }
}
