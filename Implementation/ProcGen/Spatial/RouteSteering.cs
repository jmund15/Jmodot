namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Implementation.ProcGen.Graph;

/// <summary>How a loop room ranks its candidate poses: least corridor to close first, then nearest the placed room its loop rejoins.</summary>
internal static class RouteSteering
{
    // A route room (every incident edge a Loop) prefers the candidate whose closures cost the least corridor,
    // then the candidate nearest the placed room its loop rejoins. Spine rooms keep enumeration order.

    // A rejoin door a candidate steers toward, and whether its room's port choice is frozen.
    internal readonly record struct SteerTarget(ISpatialPort Port, WorldSpan Span, bool Frozen);

    // The pose-independent half of the steering key, computed once per <c>RoomCandidates.Generate</c>.
    internal static List<SteerTarget> SteerTargetsOf(
        StringName nodeId,
        IGraphEdge anchorEdge,
        Dictionary<StringName, NodeInfo> infos,
        SearchState state)
    {
        var targets = new List<SteerTarget>();
        foreach ((StringName targetId, IGraphEdge boundary) in RejoinBoundaries(nodeId, anchorEdge, infos, state))
        {
            NodeInfo targetInfo = infos[targetId];
            CellPose targetPose = state.Poses[targetId];
            bool frozen = state.FrozenNodes.Contains(targetId);
            IEnumerable<ISpatialPort> targetPorts = frozen
                ? new[] { NodeInfo.PortByName(targetInfo, NodeInfo.DeclaredPortOn(boundary, targetId)) }
                : targetInfo.Ports.Where(p => IsUnclaimed(targetId, p, state));
            foreach (ISpatialPort targetPort in targetPorts)
            {
                targets.Add(new SteerTarget(targetPort, SpatialPoseMath.SpanOf(targetPose, targetInfo.Footprint, targetPort), frozen));
            }
        }

        return targets;
    }

    /// <summary>
    ///     Steering distance of a candidate pose: the shortest <see cref="ConnectorSolver.EstimateBridgeCells" /> between a free
    ///     port of the room and a usable port of a placed room its unplaced component rejoins, so a door
    ///     facing the rejoin door beats one behind it. <see cref="int.MaxValue" /> when no such bridge exists.
    /// </summary>
    internal static int SteerDistance(
        List<SteerTarget> targets,
        StringName nodeId,
        CellPose pose,
        IReadOnlySet<StringName> boundByCandidate,
        Dictionary<StringName, NodeInfo> infos,
        SearchState state)
    {
        if (targets.Count == 0)
        {
            return int.MaxValue;
        }

        NodeInfo info = infos[nodeId];
        var freeAnchors = info.Ports
            .Where(p => !boundByCandidate.Contains(p.Name) && IsUnclaimed(nodeId, p, state))
            .Select(p => (Port: p, Span: SpatialPoseMath.SpanOf(pose, info.Footprint, p)))
            .ToList();

        int best = int.MaxValue;
        foreach (SteerTarget target in targets)
        {
            foreach ((ISpatialPort port, WorldSpan span) in freeAnchors)
            {
                if (!target.Frozen && !PortCompatibility.Matches(target.Port, port))
                {
                    continue;
                }

                (WorldPort AWindow, WorldPort BWindow)? windows = SpatialPoseMath.ConnectorWindows(span, target.Span);
                if (!windows.HasValue)
                {
                    continue;
                }

                // Only a shorter bridge changes the answer, and capping at the best so far skips the rest unenumerated.
                best = Math.Min(
                    best,
                    ConnectorSolver.EstimateBridgeCells(windows.Value.AWindow, windows.Value.BWindow, state.Rules.Policy, best)
                        ?? int.MaxValue);
            }
        }

        return best;
    }

    private static bool IsUnclaimed(StringName nodeId, ISpatialPort port, SearchState state)
    {
        StringName name = port.Name;
        return !state.BoundPorts.Contains((nodeId, name)) && !state.ReservedPorts.Contains((nodeId, name));
    }

    // Placed rooms adjacent to the unplaced component containing nodeId, reached over every edge except the anchor.
    private static List<(StringName TargetId, IGraphEdge Boundary)> RejoinBoundaries(
        StringName nodeId,
        IGraphEdge anchorEdge,
        Dictionary<StringName, NodeInfo> infos,
        SearchState state)
    {
        var boundaries = new List<(StringName TargetId, IGraphEdge Boundary)>();
        var component = new HashSet<StringName> { nodeId };
        var queue = new Queue<StringName>();
        queue.Enqueue(nodeId);
        while (queue.Count > 0)
        {
            StringName current = queue.Dequeue();
            foreach (IGraphEdge edge in infos[current].Edges)
            {
                if (ReferenceEquals(edge, anchorEdge))
                {
                    continue;
                }

                StringName other = NodeInfo.OtherEnd(edge, current);
                if (state.Poses.ContainsKey(other))
                {
                    boundaries.Add((other, edge));
                }
                else if (component.Add(other))
                {
                    queue.Enqueue(other);
                }
            }
        }

        return boundaries;
    }

    #region Test Helpers
#if TOOLS
    /// <summary>The steering key of one candidate pose of <paramref name="nodeId" /> on <paramref name="state" />, as <see cref="RoomCandidates.Generate"/> computes it.</summary>
    internal static int SteerDistanceForTest(
        IFloorGraph graph,
        StringName nodeId,
        IGraphEdge anchorEdge,
        CellPose pose,
        IReadOnlySet<StringName> boundByCandidate,
        SearchState state)
    {
        var infos = NodeInfo.BuildAll(graph);
        return SteerDistance(SteerTargetsOf(nodeId, anchorEdge, infos, state), nodeId, pose, boundByCandidate, infos, state);
    }
#endif
    #endregion
}
