namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Implementation.ProcGen.Graph;

/// <summary>Every pose one room can take against the rooms already placed, in the order the search tries them.</summary>
internal static class RoomCandidates
{
    internal static List<RoomCandidate> Generate(
        StringName nodeId,
        IReadOnlySet<IGraphEdge> keptDoors,
        Dictionary<StringName, NodeInfo> infos,
        SearchState state)
    {
        NodeInfo info = infos[nodeId];
        int spaceConflicts = 0;
        int bindingConflicts = 0;
        var candidates = new List<RoomCandidate>();

        var placedNeighborEdges = info.Edges
            .Where(e => state.Poses.ContainsKey(NodeInfo.OtherEnd(e, nodeId)))
            .ToList();

        if (placedNeighborEdges.Count == 0)
        {
            foreach (CellPose pose in RootPoses(info, state))
            {
                if (PassesPlacementFilters(nodeId, pose, new List<(IGraphEdge, StringName, StringName, PortOpening, PortOpening)>(), info, state, ref spaceConflicts, ref bindingConflicts))
                {
                    candidates.Add(new RoomCandidate(pose, new List<(IGraphEdge, StringName, StringName, PortOpening, PortOpening)>()));
                }
            }
        }
        else
        {
            IGraphEdge anchorEdge = placedNeighborEdges[0];
            foreach (RoomCandidate candidate in AnchoredCandidates(nodeId, anchorEdge, placedNeighborEdges, keptDoors, info, infos, state, ref spaceConflicts, ref bindingConflicts))
            {
                candidates.Add(candidate);
            }

            if (info.Edges.IsRouteRoom())
            {
                List<RouteSteering.SteerTarget> steerTargets = RouteSteering.SteerTargetsOf(nodeId, anchorEdge, infos, state);
                candidates = candidates
                    .OrderBy(c => CorridorCells(c))
                    .ThenBy(c => RouteSteering.SteerDistance(steerTargets, nodeId, c.Pose, c.Bindings.Select(b => b.MyPort).ToHashSet(), infos, state))
                    .ToList();
            }
        }

        if (candidates.Count == 0)
        {
            state.LastConflictCause = spaceConflicts >= bindingConflicts && spaceConflicts > 0
                ? EmbedFailureCause.SpaceTight
                : EmbedFailureCause.NoBinding;
        }

        return candidates;
    }

    private static IEnumerable<CellPose> RootPoses(NodeInfo info, SearchState state)
    {
        if (state.Poses.Count == 0)
        {
            for (int yaw = 0; yaw < 4; yaw++)
            {
                yield return new CellPose(Vector3I.Zero, (YawQuadrant)yaw);
            }

            yield break;
        }

        (Vector3I min, Vector3I max) = state.CurrentBounds(null);
        Vector3I span = SpatialPoseMath.RotateSize(info.Footprint, YawQuadrant.Yaw0);
        for (int z = min.Z - span.Z; z <= max.Z + 1; z++)
        {
            for (int x = min.X - span.X; x <= max.X + 1; x++)
            {
                for (int yaw = 0; yaw < 4; yaw++)
                {
                    yield return new CellPose(new Vector3I(x, 0, z), (YawQuadrant)yaw);
                }
            }
        }
    }

    private static IEnumerable<RoomCandidate> AnchoredCandidates(
        StringName nodeId,
        IGraphEdge anchorEdge,
        List<IGraphEdge> placedNeighborEdges,
        IReadOnlySet<IGraphEdge> keptDoors,
        NodeInfo info,
        Dictionary<StringName, NodeInfo> infos,
        SearchState state,
        ref int spaceConflicts,
        ref int bindingConflicts)
    {
        var results = new List<RoomCandidate>();
        StringName anchorId = NodeInfo.OtherEnd(anchorEdge, nodeId);
        NodeInfo anchorInfo = infos[anchorId];
        CellPose anchorPose = state.Poses[anchorId];

        foreach ((ISpatialPort anchorPort, ISpatialPort myPort) in PortPairs(anchorEdge, anchorId, nodeId, anchorInfo, info, !keptDoors.Contains(anchorEdge), state))
        {
            if (!PortCompatibility.Matches(anchorPort, myPort))
            {
                bindingConflicts++;
                continue;
            }

            WorldSpan anchorSpan = SpatialPoseMath.SpanOf(anchorPose, anchorInfo.Footprint, anchorPort);
            for (int yaw = 0; yaw < 4; yaw++)
            {
                bool anySlide = false;
                foreach (Vector3I origin in SpatialPoseMath.AbutmentSlides(anchorSpan, myPort, info.Footprint, (YawQuadrant)yaw))
                {
                    anySlide = true;
                    var pose = new CellPose(origin, (YawQuadrant)yaw);

                    // The closure search below is the costly step, so a slide onto occupied cells stops here.
                    if (state.Occupancy.Overlaps(origin, SpatialPoseMath.RotateSize(info.Footprint, pose.Yaw)))
                    {
                        spaceConflicts++;
                        continue;
                    }
                    WorldPort? window = SpatialPoseMath.SharedOpening(
                        anchorSpan, SpatialPoseMath.SpanOf(pose, info.Footprint, myPort));
                    if (window == null)
                    {
                        bindingConflicts++;
                        continue;
                    }

                    var bindings = new List<(IGraphEdge Edge, StringName MyPort, StringName OtherPort, PortOpening MyOpening, PortOpening OtherOpening)>
                    {
                        (
                            anchorEdge,
                            myPort.Name,
                            anchorPort.Name,
                            SpatialPoseMath.ToOpening(window.Value, pose, info.Footprint, myPort),
                            SpatialPoseMath.ToOpening(window.Value, anchorPose, anchorInfo.Footprint, anchorPort)),
                    };

                    var realizations = new List<(IGraphEdge Edge, ConnectorPath Connector)>();
                    if (!TryCloseRemainingEdges(nodeId, pose, placedNeighborEdges, anchorEdge, bindings, realizations, keptDoors, info, infos, state))
                    {
                        bindingConflicts++;
                        continue;
                    }

                    if (!PassesPlacementFilters(nodeId, pose, bindings, info, state, ref spaceConflicts, ref bindingConflicts))
                    {
                        continue;
                    }

                    var candidate = new RoomCandidate(pose, bindings);
                    candidate.Realizations.AddRange(realizations);
                    results.Add(candidate);
                }

                if (!anySlide)
                {
                    bindingConflicts++;
                }
            }
        }

        return results;
    }

    // A placed neighbour FROZEN before this pass began must keep the edge's DECLARED port, so a
    // committed loop/branch cannot consume a spare port that a later sub-graph needs. Neighbours placed
    // WITHIN this pass keep a block edge's rebind freedom; the set is empty for the holistic embed.
    private static IEnumerable<ISpatialPort> AnchorPortCandidates(
        IGraphEdge edge, StringName neighborId, NodeInfo neighborInfo, SearchState state)
    {
        if (state.FrozenNodes.Contains(neighborId))
        {
            StringName declared = edge.From.Id == neighborId ? edge.FromPort : edge.ToPort;
            return new[] { NodeInfo.PortByName(neighborInfo, declared) };
        }

        return neighborInfo.Ports;
    }

    // A declared pair is stale when an earlier loop re-bound onto one of its doors: the graph still names the door,
    // the layout no longer has it free.
    private static bool IsBoundElsewhere(
        StringName otherId, StringName otherPort, StringName nodeId, StringName myPort, SearchState state) =>
        state.BoundPorts.Contains((otherId, otherPort)) || state.BoundPorts.Contains((nodeId, myPort));

    private static IEnumerable<(ISpatialPort AnchorPort, ISpatialPort MyPort)> PortPairs(
        IGraphEdge anchorEdge,
        StringName anchorId,
        StringName nodeId,
        NodeInfo anchorInfo,
        NodeInfo info,
        bool rebind,
        SearchState state)
    {
        if (!rebind)
        {
            (StringName anchorPortName, StringName myPortName) = anchorEdge.From.Id == anchorId
                ? (anchorEdge.FromPort, anchorEdge.ToPort)
                : (anchorEdge.ToPort, anchorEdge.FromPort);
            if (!IsBoundElsewhere(anchorId, anchorPortName, nodeId, myPortName, state))
            {
                yield return (NodeInfo.PortByName(anchorInfo, anchorPortName), NodeInfo.PortByName(info, myPortName));
            }

            yield break;
        }

        foreach (ISpatialPort anchorPort in AnchorPortCandidates(anchorEdge, anchorId, anchorInfo, state))
        {
            if (state.BoundPorts.Contains((anchorId, anchorPort.Name)) ||
                state.ReservedPorts.Contains((anchorId, anchorPort.Name)))
            {
                continue;
            }

            foreach (ISpatialPort myPort in info.Ports)
            {
                if (state.ReservedPorts.Contains((nodeId, myPort.Name)))
                {
                    continue;
                }

                yield return (anchorPort, myPort);
            }
        }
    }

    private static bool TryCloseRemainingEdges(
        StringName nodeId,
        CellPose pose,
        List<IGraphEdge> placedNeighborEdges,
        IGraphEdge anchorEdge,
        List<(IGraphEdge Edge, StringName MyPort, StringName OtherPort, PortOpening MyOpening, PortOpening OtherOpening)> bindings,
        List<(IGraphEdge Edge, ConnectorPath Connector)> realizations,
        IReadOnlySet<IGraphEdge> keptDoors,
        NodeInfo info,
        Dictionary<StringName, NodeInfo> infos,
        SearchState state)
    {
        Vector3I candidateSize = SpatialPoseMath.RotateSize(info.Footprint, pose.Yaw);
        var candidateLocalObstacles = new List<(Vector3I Origin, Vector3I Size)> { (pose.Origin, candidateSize) };
        foreach ((IGraphEdge _, ConnectorPath connector) in realizations)
        {
            candidateLocalObstacles.AddRange(connector.Boxes);
        }

        foreach (IGraphEdge edge in placedNeighborEdges)
        {
            if (ReferenceEquals(edge, anchorEdge))
            {
                continue;
            }

            StringName otherId = NodeInfo.OtherEnd(edge, nodeId);
            NodeInfo otherInfo = infos[otherId];
            CellPose otherPose = state.Poses[otherId];
            bool closed = false;

            foreach ((ISpatialPort otherPort, ISpatialPort myPort) in ClosurePairs(edge, otherId, nodeId, otherInfo, info, !keptDoors.Contains(edge), state, bindings))
            {
                if (!PortCompatibility.Matches(otherPort, myPort))
                {
                    continue;
                }

                WorldSpan otherSpan = SpatialPoseMath.SpanOf(otherPose, otherInfo.Footprint, otherPort);
                WorldSpan mySpan = SpatialPoseMath.SpanOf(pose, info.Footprint, myPort);
                WorldPort? shared = SpatialPoseMath.SharedOpening(otherSpan, mySpan);
                if (shared != null)
                {
                    bindings.Add((
                        edge,
                        myPort.Name,
                        otherPort.Name,
                        SpatialPoseMath.ToOpening(shared.Value, pose, info.Footprint, myPort),
                        SpatialPoseMath.ToOpening(shared.Value, otherPose, otherInfo.Footprint, otherPort)));
                    closed = true;
                    break;
                }

                if (state.Rules.Policy == ConnectorPolicy.AbutmentOnly || edge.Provenance.Kind != EdgeProvenanceKind.Loop ||
                    !otherInfo.Template.CanRealizeConnectorAt(otherPort) || !info.Template.CanRealizeConnectorAt(myPort))
                {
                    continue;
                }

                (WorldPort OtherWindow, WorldPort MyWindow)? windows = SpatialPoseMath.ConnectorWindows(otherSpan, mySpan);
                if (!windows.HasValue)
                {
                    continue;
                }

                int maxLengthCells = state.Rules.MaxLengthCells > 0
                    ? state.Rules.MaxLengthCells
                    : Math.Max(state.EnvelopeSize.X, state.EnvelopeSize.Z);
                if (!ConnectorSolver.EstimateBridgeCells(windows.Value.OtherWindow, windows.Value.MyWindow, state.Rules.Policy, maxLengthCells).HasValue)
                {
                    continue;
                }

#if TOOLS
                state.ConnectorSolveCalls++;
#endif
                ConnectorPath? path = ConnectorSolver.Solve(
                    windows.Value.OtherWindow, windows.Value.MyWindow, state.Occupancy, candidateLocalObstacles, state.EnvelopeSize,
                    maxLengthCells, state.Rules.Policy);
                if (path == null)
                {
                    continue;
                }

                ConnectorPath connector = path.Value;

                // The placement filters span-checked the candidate BEFORE these boxes existed, and
                // only later nodes re-fold Regions — so the union of the committed floor, the
                // candidate, and the new boxes must be span-checked here or the last-realized
                // connector can push the layout past the envelope unnoticed.
                if (!RealizationFitsEnvelope(candidateLocalObstacles, connector.Boxes, state))
                {
                    continue;
                }

                bindings.Add((
                    edge,
                    myPort.Name,
                    otherPort.Name,
                    SpatialPoseMath.ToOpening(windows.Value.MyWindow, pose, info.Footprint, myPort),
                    SpatialPoseMath.ToOpening(windows.Value.OtherWindow, otherPose, otherInfo.Footprint, otherPort)));
                realizations.Add((edge, connector));
                candidateLocalObstacles.AddRange(connector.Boxes);
                closed = true;
                break;
            }

            if (!closed)
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<(ISpatialPort OtherPort, ISpatialPort MyPort)> ClosurePairs(
        IGraphEdge edge,
        StringName otherId,
        StringName nodeId,
        NodeInfo otherInfo,
        NodeInfo info,
        bool rebind,
        SearchState state,
        List<(IGraphEdge Edge, StringName MyPort, StringName OtherPort, PortOpening MyOpening, PortOpening OtherOpening)> bindings)
    {
        if (!rebind)
        {
            (StringName otherPortName, StringName myPortName) = edge.From.Id == otherId
                ? (edge.FromPort, edge.ToPort)
                : (edge.ToPort, edge.FromPort);
            if (!IsBoundElsewhere(otherId, otherPortName, nodeId, myPortName, state))
            {
                yield return (NodeInfo.PortByName(otherInfo, otherPortName), NodeInfo.PortByName(info, myPortName));
            }

            yield break;
        }

        var myUsed = bindings.Select(b => b.MyPort).ToHashSet();
        foreach (ISpatialPort otherPort in AnchorPortCandidates(edge, otherId, otherInfo, state))
        {
            if (state.BoundPorts.Contains((otherId, otherPort.Name)) ||
                state.ReservedPorts.Contains((otherId, otherPort.Name)))
            {
                continue;
            }

            foreach (ISpatialPort myPort in info.Ports)
            {
                if (myUsed.Contains(myPort.Name) ||
                    state.ReservedPorts.Contains((nodeId, myPort.Name)))
                {
                    continue;
                }

                yield return (otherPort, myPort);
            }
        }
    }

    private static bool PassesPlacementFilters(
        StringName nodeId,
        CellPose pose,
        List<(IGraphEdge Edge, StringName MyPort, StringName OtherPort, PortOpening MyOpening, PortOpening OtherOpening)> bindings,
        NodeInfo info,
        SearchState state,
        ref int spaceConflicts,
        ref int bindingConflicts)
    {
        Vector3I size = SpatialPoseMath.RotateSize(info.Footprint, pose.Yaw);
        if (state.Occupancy.Overlaps(pose.Origin, size))
        {
            spaceConflicts++;
            return false;
        }

        (Vector3I min, Vector3I max) = state.CurrentBounds((pose.Origin, size));
        Vector3I span = max - min;
        if (span.X > state.EnvelopeSize.X || span.Y > state.EnvelopeSize.Y || span.Z > state.EnvelopeSize.Z)
        {
            spaceConflicts++;
            return false;
        }

        if (!PassesResidualDegreePruning(nodeId, pose, bindings, info, state))
        {
            bindingConflicts++;
            return false;
        }

        return true;
    }

    private static bool PassesResidualDegreePruning(
        StringName nodeId,
        CellPose pose,
        List<(IGraphEdge Edge, StringName MyPort, StringName OtherPort, PortOpening MyOpening, PortOpening OtherOpening)> bindings,
        NodeInfo info,
        SearchState state)
    {
        var usedPorts = bindings.Select(b => b.MyPort).ToHashSet();
        int unboundRebindableEdges = 0;
        foreach (IGraphEdge edge in info.Edges)
        {
            if (state.EdgeBindings.ContainsKey(edge) || bindings.Any(b => ReferenceEquals(b.Edge, edge)))
            {
                continue;
            }

            StringName stagePort = edge.From.Id == nodeId ? edge.FromPort : edge.ToPort;
            if (state.ReservedPorts.Contains((nodeId, stagePort)))
            {
                // Tree edges keep their stage-1 binding: THAT exact port must stay exposable —
                // another free face is no substitute.
                if (OutwardSpanBlocked(pose, info.Footprint, NodeInfo.PortByName(info, stagePort), state))
                {
                    return false;
                }

                continue;
            }

            unboundRebindableEdges++;
        }

        if (unboundRebindableEdges <= 0)
        {
            return true;
        }

        int usableFreePorts = 0;
        foreach (ISpatialPort port in info.Ports)
        {
            if (usedPorts.Contains(port.Name) ||
                state.BoundPorts.Contains((nodeId, port.Name)) ||
                state.ReservedPorts.Contains((nodeId, port.Name)))
            {
                continue;
            }

            if (!OutwardSpanBlocked(pose, info.Footprint, port, state))
            {
                usableFreePorts++;
            }
        }

        return usableFreePorts >= unboundRebindableEdges;
    }

    internal static bool OutwardSpanBlocked(CellPose pose, Vector3I footprint, ISpatialPort port, SearchState state)
    {
        WorldSpan span = SpatialPoseMath.SpanOf(pose, footprint, port);
        Vector3I outwardStep = SpatialPoseMath.OutsideStep(span.Face);
        Vector3I tangent = span.Face is PortFace.XPos or PortFace.XNeg ? new Vector3I(0, 0, 1) : new Vector3I(1, 0, 0);

        // A face pressed against the envelope boundary cannot expose an edge either: an outward cell that would push
        // the layout's span past the envelope can never take a neighbor (coordinates are translation-relative, so
        // this is a SIZE fold). The candidate's own region is folded explicitly — it is not in state yet.
        Vector3I ownSize = SpatialPoseMath.RotateSize(footprint, pose.Yaw);
        (Vector3I ownMin, Vector3I ownMax) = state.CurrentBounds((pose.Origin, ownSize));
        int freeRun = 0;
        for (int t = 0; t < span.SpanCells; t++)
        {
            Vector3I cell = span.AnchorCells + outwardStep + (tangent * t);
            Vector3I min = new(Math.Min(ownMin.X, cell.X), Math.Min(ownMin.Y, cell.Y), Math.Min(ownMin.Z, cell.Z));
            Vector3I max = new(Math.Max(ownMax.X, cell.X + 1), Math.Max(ownMax.Y, cell.Y + 1), Math.Max(ownMax.Z, cell.Z + 1));
            Vector3I grown = max - min;
            bool blocked = state.Occupancy.Overlaps(cell, new Vector3I(1, 1, 1)) ||
                grown.X > state.EnvelopeSize.X || grown.Y > state.EnvelopeSize.Y || grown.Z > state.EnvelopeSize.Z;
            freeRun = blocked ? 0 : freeRun + 1;
            if (freeRun >= span.MinWidthCells)
            {
                return false;
            }
        }

        return true;
    }

    private static bool RealizationFitsEnvelope(
        IReadOnlyList<(Vector3I Origin, Vector3I Size)> candidateLocalObstacles,
        IReadOnlyList<(Vector3I Origin, Vector3I Size)> boxes,
        SearchState state)
    {
        (Vector3I min, Vector3I max) = state.CurrentBounds(null);
        foreach ((Vector3I origin, Vector3I size) in candidateLocalObstacles.Concat(boxes))
        {
            min = new Vector3I(Math.Min(min.X, origin.X), Math.Min(min.Y, origin.Y), Math.Min(min.Z, origin.Z));
            Vector3I end = origin + size;
            max = new Vector3I(Math.Max(max.X, end.X), Math.Max(max.Y, end.Y), Math.Max(max.Z, end.Z));
        }

        Vector3I span = max - min;
        return span.X <= state.EnvelopeSize.X && span.Y <= state.EnvelopeSize.Y && span.Z <= state.EnvelopeSize.Z;
    }

    private static int CorridorCells(RoomCandidate candidate) => candidate.Realizations.Sum(r => r.Connector.LengthCells);
}

/// <summary>One pose a room can take, with the doors it binds and the corridors it needs.</summary>
internal sealed class RoomCandidate
{
    internal RoomCandidate(CellPose pose, List<(IGraphEdge Edge, StringName MyPort, StringName OtherPort, PortOpening MyOpening, PortOpening OtherOpening)> bindings)
    {
        this.Pose = pose;
        this.Bindings = bindings;
    }

    internal CellPose Pose { get; }

    internal List<(IGraphEdge Edge, StringName MyPort, StringName OtherPort, PortOpening MyOpening, PortOpening OtherOpening)> Bindings { get; }

    internal List<(IGraphEdge Edge, ConnectorPath Connector)> Realizations { get; } = new();
}
