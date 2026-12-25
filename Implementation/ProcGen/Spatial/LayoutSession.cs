namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>
///     The grid layout of one floor: each graph laid is trial-embedded onto a clone of the laid rooms and adopted only
///     when every new room places, so the session always holds a layout that fits. Stateful (unlike the stateless
///     <see cref="GridFloorEmbedder" />) — one session per floor.
/// </summary>
internal sealed class LayoutSession : IFloorLayoutSession
{
    private readonly GridFloorEmbedder _embedder;
    private readonly GeometryEnvelope _envelope;
    private readonly EmbedderSettings _settings;
    private readonly ConnectorRules _rules;

    // Null until the first graph is laid.
    private GridFloorEmbedder.SearchState? _state;
    private IFloorGraph? _committed;

    internal LayoutSession(
        GridFloorEmbedder embedder, GeometryEnvelope envelope, EmbedderSettings settings, ConnectorRules rules)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        this._embedder = embedder;
        this._envelope = envelope;
        this._settings = settings;
        this._rules = rules;
    }

    /// <inheritdoc />
    public EmbedFailure? Lay(IFloorGraph graphSoFar)
    {
        ArgumentNullException.ThrowIfNull(graphSoFar);
        if (this._state == null)
        {
            GridFloorEmbedder.SearchState first =
                this._embedder.BuildState(graphSoFar, this._envelope, this._settings, this._rules);
            if (first.BackboneFailure is { } missed)
            {
                return new EmbedFailure(missed.FailureCause!.Value, missed.FailingNodeId);
            }

            this._state = first;
            this._committed = graphSoFar;
            return null;
        }

        GridFloorEmbedder.SearchState trial = this._state.Clone();
        FloorEmbedResult result = this._embedder.Extend(
            trial, graphSoFar, this._envelope, this._settings, this._settings.TrialRepairBudget);
        if (!result.Succeeded)
        {
            return new EmbedFailure(result.FailureCause!.Value, result.FailingNodeId);
        }

        this._state = trial;
        this._committed = graphSoFar;
        return null;
    }

    /// <inheritdoc />
    public bool TryGetPlacement(StringName room, out CellPlacement placement)
    {
        if (this.LaidRoom(room, out CellPose pose) is { } spatial)
        {
            placement = new CellPlacement(pose.Origin, pose.Yaw, SpatialPoseMath.RotateSize(spatial.FootprintCells, pose.Yaw));
            return true;
        }

        placement = default;
        return false;
    }

    /// <inheritdoc />
    public bool IsDoorClear(StringName room, StringName door)
    {
        if (this.LaidRoom(room, out CellPose pose) is not { } spatial)
        {
            return true;
        }

        ISpatialPort? port = spatial.Ports.OfType<ISpatialPort>().FirstOrDefault(p => p.Name == door);
        return port == null
               || (!this._state!.BoundPorts.Contains((room, door))
                   && !GridFloorEmbedder.OutwardSpanBlocked(pose, spatial.FootprintCells, port, this._state));
    }

    /// <inheritdoc />
    public int? CorridorCells(StringName a, StringName aDoor, StringName b, StringName bDoor)
    {
        WorldSpan? from = this.PlacedPortWorld(a, aDoor);
        WorldSpan? to = this.PlacedPortWorld(b, bDoor);
        if (!from.HasValue || !to.HasValue)
        {
            return null;
        }

        (WorldPort AWindow, WorldPort BWindow)? windows = SpatialPoseMath.ConnectorWindows(from.Value, to.Value);
        return windows.HasValue
            ? ConnectorSolver.EstimateBridgeCells(windows.Value.AWindow, windows.Value.BWindow, this._rules.Policy)
            : null;
    }

    /// <inheritdoc />
    public FloorEmbedResult Finish(IFloorGraph graph)
        => this._state == null
            ? this._embedder.Embed(graph, this._envelope, this._settings, this._rules)
            : this._embedder.Extend(this._state, graph, this._envelope, this._settings);

    /// <summary>The openable run of a laid room's door in world cells, or null when the room has no place or no such door.</summary>
    internal WorldSpan? PlacedPortWorld(StringName nodeId, StringName portName)
    {
        if (this.LaidRoom(nodeId, out CellPose pose) is not { } spatial)
        {
            return null;
        }

        ISpatialPort? port = spatial.Ports.OfType<ISpatialPort>().FirstOrDefault(p => p.Name == portName);
        return port == null ? null : SpatialPoseMath.SpanOf(pose, spatial.FootprintCells, port);
    }

    private ISpatialNodeTemplate? LaidRoom(StringName room, out CellPose pose)
    {
        pose = default;
        if (this._state == null || !this._state.Poses.TryGetValue(room, out pose))
        {
            return null;
        }

        return this._committed!.Nodes.FirstOrDefault(n => n.Id == room)?.Template as ISpatialNodeTemplate;
    }

    #region Test Helpers
#if TOOLS
    /// <summary>
    ///     The committed layout at one moment, of a session with a graph laid: poses and bound ports copied, the occupancy index and committed graph shared. A committed
    ///     trial replaces the session's state rather than mutating it, so a taken snapshot keeps its meaning.
    /// </summary>
    internal readonly record struct LayoutSnapshot(
        IReadOnlyDictionary<StringName, CellPose> Poses,
        IReadOnlySet<(StringName NodeId, StringName PortName)> BoundPorts,
        OccupancyIndex Occupancy,
        IFloorGraph Graph);

    internal LayoutSnapshot Snapshot => new(
        new Dictionary<StringName, CellPose>(this._state!.Poses),
        new HashSet<(StringName NodeId, StringName PortName)>(this._state.BoundPorts),
        this._state.Occupancy,
        this._committed!);
#endif
    #endregion
}
