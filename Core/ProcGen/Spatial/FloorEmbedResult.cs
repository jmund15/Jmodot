namespace Jmodot.Core.ProcGen.Spatial;

using System.Collections.Generic;
using Godot;

/// <summary>
///     The embedder's outcome (design-se §4). On success: one <see cref="CellPlacement" /> per node
///     and one <see cref="DoorwayPose" /> per edge — the doorway list doubles as the binding record
///     (final port pair per edge). On failure: a typed cause + the failing node id; collections are
///     empty, never null, as they are on a default-constructed instance, which reports failure.
/// </summary>
public readonly struct FloorEmbedResult
{
    private static readonly IReadOnlyDictionary<StringName, CellPlacement> EmptyLayout =
        new Dictionary<StringName, CellPlacement>();

    private static readonly IReadOnlyList<DoorwayPose> EmptyDoorways = new List<DoorwayPose>();

    private static readonly IReadOnlyList<ConnectorRealization> EmptyConnectors = new List<ConnectorRealization>();

    private readonly IReadOnlyDictionary<StringName, CellPlacement>? _layout;
    private readonly IReadOnlyList<DoorwayPose>? _doorways;
    private readonly IReadOnlyList<ConnectorRealization>? _connectors;

    private FloorEmbedResult(
        bool succeeded,
        IReadOnlyDictionary<StringName, CellPlacement> layout,
        IReadOnlyList<DoorwayPose> doorways,
        IReadOnlyList<ConnectorRealization> connectors,
        EmbedFailureCause? failureCause,
        StringName? failingNodeId)
    {
        this.Succeeded = succeeded;
        this._layout = layout;
        this._doorways = doorways;
        this._connectors = connectors;
        this.FailureCause = failureCause;
        this.FailingNodeId = failingNodeId;
    }

    public bool Succeeded { get; }

    public IReadOnlyDictionary<StringName, CellPlacement> Layout => this._layout ?? EmptyLayout;

    public IReadOnlyList<DoorwayPose> Doorways => this._doorways ?? EmptyDoorways;

    /// <summary>Published loop connectors, empty when none were synthesized.</summary>
    public IReadOnlyList<ConnectorRealization> Connectors => this._connectors ?? EmptyConnectors;

    public EmbedFailureCause? FailureCause { get; }

    public StringName? FailingNodeId { get; }

    public static FloorEmbedResult Success(
        IReadOnlyDictionary<StringName, CellPlacement> layout,
        IReadOnlyList<DoorwayPose> doorways,
        IReadOnlyList<ConnectorRealization>? connectors = null)
    {
        return new FloorEmbedResult(true, layout, doorways, connectors ?? EmptyConnectors, null, null);
    }

    public static FloorEmbedResult Failure(EmbedFailureCause cause, StringName failingNodeId)
    {
        return new FloorEmbedResult(false, EmptyLayout, EmptyDoorways, EmptyConnectors, cause, failingNodeId);
    }
}
