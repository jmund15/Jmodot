namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>The check that refuses a block whose cycles no arrangement of door positions can close, before any search.</summary>
internal static class ClosureCheck
{
    private const int AxisSumStateCap = 4096;

    internal static FloorEmbedResult? Check(GraphBlock block, Dictionary<StringName, NodeInfo> infos, SearchState state)
    {
        foreach (IReadOnlyList<IGraphEdge> cycle in block.Cycles)
        {
            // Both tests below add up door positions only, and a corridor adds free length and sideways shift.
            if (MayTakeCorridor(cycle, infos, state.Rules))
            {
                continue;
            }

            var cycleNodes = BlockExtractor.CycleNodeRing(cycle);
            var perNodeDeltas = cycleNodes
                .Select(id => AnchorDeltaOptionsOf(infos[id], state))
                .ToList();

            bool parityFeasible = JointParityFeasible(perNodeDeltas);
            bool magnitudeFeasible = AxisSumFeasible(perNodeDeltas, d => d.X) && AxisSumFeasible(perNodeDeltas, d => d.Y);
            if (parityFeasible && magnitudeFeasible)
            {
                continue;
            }

            StringName failing = cycleNodes
                .OrderBy(id => PlacementOrder.Fnv1A64(id.ToString()))
                .ThenBy(id => id.ToString(), StringComparer.Ordinal)
                .First();
            return FloorEmbedResult.Failure(EmbedFailureCause.ClosureParity, failing);
        }

        return null;
    }

    private static bool MayTakeCorridor(
        IReadOnlyList<IGraphEdge> cycle, Dictionary<StringName, NodeInfo> infos, ConnectorRules rules)
    {
        if (rules.Policy == ConnectorPolicy.AbutmentOnly)
        {
            return false;
        }

        return cycle.Any(edge =>
        {
            if (edge.Provenance.Kind != EdgeProvenanceKind.Loop)
            {
                return false;
            }

            NodeInfo from = infos[edge.From.Id];
            NodeInfo to = infos[edge.To.Id];
            return from.Ports.Any(a => from.Template.CanRealizeConnectorAt(a) && to.Ports.Any(b =>
                to.Template.CanRealizeConnectorAt(b) && PortCompatibility.Matches(a, b)));
        });
    }

    // A template's anchor deltas depend only on its ports and footprint, and every window choice multiplies them, so one
    // floor computes them once per template and shares them across trial clones.
    private static List<Vector2I> AnchorDeltaOptionsOf(NodeInfo info, SearchState state)
    {
        if (!state.AnchorDeltaCache.TryGetValue(info.Template, out List<Vector2I>? options))
        {
            options = AnchorDeltaOptions(info);
            state.AnchorDeltaCache[info.Template] = options;
        }

        return options;
    }

    /// <summary>
    ///     Every achievable (Δx, Δz) between two distinct port anchors of the node, over all four
    ///     yaws — the node's possible contribution to a cycle's closure displacement.
    /// </summary>
    private static List<Vector2I> AnchorDeltaOptions(NodeInfo info)
    {
        var options = new HashSet<Vector2I>();
        foreach (ISpatialPort exit in info.Ports)
        {
            foreach (ISpatialPort entry in info.Ports)
            {
                if (ReferenceEquals(exit, entry))
                {
                    continue;
                }

                for (int yaw = 0; yaw < 4; yaw++)
                {
                    foreach (Vector3I a in WindowAnchors(exit, info.Footprint, (YawQuadrant)yaw))
                    {
                        foreach (Vector3I b in WindowAnchors(entry, info.Footprint, (YawQuadrant)yaw))
                        {
                            options.Add(new Vector2I(a.X - b.X, a.Z - b.Z));
                        }
                    }
                }
            }
        }

        return options.ToList();
    }

    // The min-corner anchor of every door window a port admits, template-local after the yaw: each width in its range at
    // each start inside its run. A port whose run equals its width has one.
    private static IEnumerable<Vector3I> WindowAnchors(ISpatialPort port, Vector3I footprint, YawQuadrant yaw)
    {
        var pose = new CellPose(Vector3I.Zero, yaw);
        for (int width = port.MinWidthCells; width <= port.WidthCells; width++)
        {
            for (int offset = port.OffsetCells; offset + width <= port.OffsetCells + port.SpanCells; offset++)
            {
                yield return SpatialPoseMath.WindowOf(pose, footprint, port, new PortOpening(offset, width)).AnchorCells;
            }
        }
    }

    private static bool JointParityFeasible(List<List<Vector2I>> perNodeDeltas)
    {
        var reachable = new HashSet<(int X, int Z)> { (0, 0) };
        foreach (List<Vector2I> options in perNodeDeltas)
        {
            var parities = options.Select(d => (d.X & 1, d.Y & 1)).Distinct().ToList();
            var next = new HashSet<(int X, int Z)>();
            foreach ((int X, int Z) sum in reachable)
            {
                foreach ((int x, int z) in parities)
                {
                    next.Add(((sum.X + x) & 1, (sum.Z + z) & 1));
                }
            }

            reachable = next;
        }

        return reachable.Contains((0, 0));
    }

    private static bool AxisSumFeasible(List<List<Vector2I>> perNodeDeltas, Func<Vector2I, int> axis)
    {
        var reachable = new HashSet<int> { 0 };
        foreach (List<Vector2I> options in perNodeDeltas)
        {
            var values = options.Select(axis).Distinct().ToList();
            var next = new HashSet<int>();
            foreach (int sum in reachable)
            {
                foreach (int value in values)
                {
                    next.Add(sum + value);
                }
            }

            if (next.Count > AxisSumStateCap)
            {
                return true;
            }

            reachable = next;
        }

        return reachable.Contains(0);
    }
}
