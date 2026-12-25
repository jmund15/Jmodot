namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>What one search has placed so far: poses, occupied cells, bound doors and corridors.</summary>
internal sealed class SearchState
{
    internal SearchState(int budget, Vector3I envelopeSize, ConnectorRules rules)
    {
        this.Budget = budget;
        this.EnvelopeSize = envelopeSize;
        this.Rules = rules;
    }

    internal Dictionary<StringName, CellPose> Poses { get; } = new();

    internal OccupancyIndex Occupancy { get; private set; } = new();

    internal HashSet<(StringName NodeId, StringName PortName)> BoundPorts { get; } = new();

    internal Dictionary<ISpatialNodeTemplate, List<Vector2I>> AnchorDeltaCache { get; private init; } = new();

    internal Dictionary<IGraphEdge, (StringName FromPort, PortOpening FromOpening, StringName ToPort, PortOpening ToOpening)> EdgeBindings { get; } = new();

    internal Dictionary<IGraphEdge, ConnectorPath> PendingRealizations { get; } = new();

    internal List<(StringName Id, Vector3I Origin, Vector3I Size)> Regions { get; } = new();

    /// <summary>Stage-1 ports of tree edges — off-limits to block re-binding, since chains/leaves keep their stage-1 bindings.</summary>
    internal HashSet<(StringName NodeId, StringName PortName)> ReservedPorts { get; } = new();

    internal List<StringName> PlacementOrder { get; } = new();

#if TOOLS
    internal int ConnectorSolveCalls { get; set; }
#endif

    /// <summary>
    ///     Nodes already placed when the CURRENT placement pass began (populated by <see cref="GridFloorEmbedder.Extend" />).
    ///     Their declared edge ports are HONORED during rebind, so a committed loop/branch cannot
    ///     cannibalize a spare port that a later sub-graph needs. Empty for the holistic
    ///     <see cref="GridFloorEmbedder.Embed" /> and for <see cref="GridFloorEmbedder.BuildState" /> (full rebind freedom — unchanged behavior).
    /// </summary>
    internal HashSet<StringName> FrozenNodes { get; } = new();

    internal int Budget { get; set; }

    internal ConnectorRules Rules { get; }

    internal Vector3I EnvelopeSize { get; }

    internal EmbedFailureCause LastConflictCause { get; set; } = EmbedFailureCause.NoBinding;

    /// <summary>
    ///     Set by <see cref="GridFloorEmbedder.BuildState" /> when the backbone does not fully place; null for a complete frozen frame.
    /// </summary>
    internal FloorEmbedResult? BackboneFailure { get; set; }

    /// <summary>
    ///     Deep copy for trial placement: a candidate loop/branch is embedded onto the clone, which is
    ///     ADOPTED only if it succeeds — so a failed trial leaves the committed state pristine (no
    ///     residual poses, occupancy, bindings, or reserved ports to corrupt later placements).
    /// </summary>
    internal SearchState Clone()
    {
        var copy = new SearchState(this.Budget, this.EnvelopeSize, this.Rules)
        {
            Occupancy = this.Occupancy.Clone(),
            AnchorDeltaCache = this.AnchorDeltaCache,
            LastConflictCause = this.LastConflictCause,
            BackboneFailure = this.BackboneFailure,
        };
        foreach (var pose in this.Poses) { copy.Poses[pose.Key] = pose.Value; }
        foreach (var bound in this.BoundPorts) { copy.BoundPorts.Add(bound); }
        foreach (var binding in this.EdgeBindings) { copy.EdgeBindings[binding.Key] = binding.Value; }
        foreach (var realization in this.PendingRealizations) { copy.PendingRealizations[realization.Key] = realization.Value; }
        foreach (var reserved in this.ReservedPorts) { copy.ReservedPorts.Add(reserved); }
        foreach (var frozen in this.FrozenNodes) { copy.FrozenNodes.Add(frozen); }
        copy.Regions.AddRange(this.Regions);
        copy.PlacementOrder.AddRange(this.PlacementOrder);
#if TOOLS
        copy.ConnectorSolveCalls = this.ConnectorSolveCalls;
#endif
        return copy;
    }

    internal (Vector3I Min, Vector3I Max) CurrentBounds((Vector3I Origin, Vector3I Size)? extraRegion)
    {
        var min = new Vector3I(int.MaxValue, int.MaxValue, int.MaxValue);
        var max = new Vector3I(int.MinValue, int.MinValue, int.MinValue);

        void Fold(Vector3I origin, Vector3I size)
        {
            min = new Vector3I(Math.Min(min.X, origin.X), Math.Min(min.Y, origin.Y), Math.Min(min.Z, origin.Z));
            Vector3I end = origin + size;
            max = new Vector3I(Math.Max(max.X, end.X), Math.Max(max.Y, end.Y), Math.Max(max.Z, end.Z));
        }

        foreach ((StringName id, Vector3I origin, Vector3I size) in this.Regions)
        {
            Fold(origin, size);
        }

        if (extraRegion != null)
        {
            Fold(extraRegion.Value.Origin, extraRegion.Value.Size);
        }

        if (min.X == int.MaxValue)
        {
            return (Vector3I.Zero, Vector3I.Zero);
        }

        return (min, max);
    }

    internal void Apply(StringName nodeId, RoomCandidate candidate, Dictionary<StringName, NodeInfo> infos)
    {
        NodeInfo info = infos[nodeId];
        Vector3I size = SpatialPoseMath.RotateSize(info.Footprint, candidate.Pose.Yaw);
        this.Poses[nodeId] = candidate.Pose;
        this.Occupancy.Add(nodeId, candidate.Pose.Origin, size);
        this.Regions.Add((nodeId, candidate.Pose.Origin, size));
        this.PlacementOrder.Add(nodeId);
        foreach ((IGraphEdge edge, StringName myPort, StringName otherPort, PortOpening myOpening, PortOpening otherOpening) in candidate.Bindings)
        {
            StringName otherId = NodeInfo.OtherEnd(edge, nodeId);
            this.BoundPorts.Add((nodeId, myPort));
            this.BoundPorts.Add((otherId, otherPort));
            this.EdgeBindings[edge] = edge.From.Id == nodeId
                ? (myPort, myOpening, otherPort, otherOpening)
                : (otherPort, otherOpening, myPort, myOpening);
        }

        for (int i = 0; i < candidate.Realizations.Count; i++)
        {
            (IGraphEdge edge, ConnectorPath connector) = candidate.Realizations[i];
            StringName connectorId = RealizationId(edge, i);
            foreach ((Vector3I origin, Vector3I connectorSize) in connector.Boxes)
            {
                this.Occupancy.Add(connectorId, origin, connectorSize);
                this.Regions.Add((connectorId, origin, connectorSize));
            }

            this.PendingRealizations[edge] = connector;
        }
    }

    internal void Undo(StringName nodeId, RoomCandidate candidate, Dictionary<StringName, NodeInfo> infos)
    {
        for (int i = 0; i < candidate.Realizations.Count; i++)
        {
            (IGraphEdge edge, ConnectorPath _) = candidate.Realizations[i];
            StringName connectorId = RealizationId(edge, i);
            this.Occupancy.Remove(connectorId);
            this.Regions.RemoveAll(r => r.Id == connectorId);
            this.PendingRealizations.Remove(edge);
        }

        this.Poses.Remove(nodeId);
        this.Occupancy.Remove(nodeId);
        this.Regions.RemoveAll(r => r.Id == nodeId);
        this.PlacementOrder.RemoveAt(this.PlacementOrder.Count - 1);
        foreach ((IGraphEdge edge, StringName myPort, StringName otherPort, PortOpening myOpening, PortOpening otherOpening) in candidate.Bindings)
        {
            StringName otherId = NodeInfo.OtherEnd(edge, nodeId);
            this.BoundPorts.Remove((nodeId, myPort));
            this.BoundPorts.Remove((otherId, otherPort));
            this.EdgeBindings.Remove(edge);
        }
    }

    private static StringName RealizationId(IGraphEdge edge, int ordinal)
        => new($"conn_{edge.From.Id}_{edge.To.Id}_{ordinal}");
}
