namespace Jmodot.Core.ProcGen.Spatial;

using System.Collections.Generic;
using Godot;

/// <summary>Published geometry for one loop edge closed by a synthesized connector.</summary>
public readonly record struct ConnectorRealization
{
    /// <summary>Graph node at the connector's first endpoint.</summary>
    public StringName FromNodeId { get; init; }

    /// <summary>Graph node at the connector's second endpoint.</summary>
    public StringName ToNodeId { get; init; }

    /// <summary>Port name at <see cref="FromNodeId" />.</summary>
    public StringName FromPort { get; init; }

    /// <summary>Port name at <see cref="ToNodeId" />.</summary>
    public StringName ToPort { get; init; }

    private readonly IReadOnlyList<CellPlacement>? _boxes;

    /// <summary>Axis-aligned connector boxes in normalized floor cells.</summary>
    public IReadOnlyList<CellPlacement> Boxes
    {
        get => this._boxes ?? System.Array.Empty<CellPlacement>();
        init => this._boxes = value;
    }

    /// <summary>Length of the connector path in cells, the quantity the authored connector cap bounds: the gap plus any
    /// sideways shift between facing doors, junction to junction for any other shape.</summary>
    public int LengthCells { get; init; }

    /// <summary>Creates a connector realization from its endpoint identity, boxes and path length.</summary>
    public ConnectorRealization(
        StringName fromNodeId,
        StringName toNodeId,
        StringName fromPort,
        StringName toPort,
        IReadOnlyList<CellPlacement> boxes,
        int lengthCells)
    {
        this.FromNodeId = fromNodeId;
        this.ToNodeId = toNodeId;
        this.FromPort = fromPort;
        this.ToPort = toPort;
        this._boxes = boxes;
        this.LengthCells = lengthCells;
    }
}
