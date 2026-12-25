namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     Concrete <see cref="IFloorGraph" />. Validates terminals, builds directed-outgoing
///     adjacency, and computes metrics on first read (cached). The node and edge lists are kept, not copied, so a
///     caller must not change them afterwards. Plain CLR —
///     the generator constructs it at runtime; it is never .tres-authored.
/// </summary>
public sealed class FloorGraph : IFloorGraph
{
    private static readonly IReadOnlyList<IGraphEdge> EmptyEdges = Array.Empty<IGraphEdge>();

    private readonly Dictionary<StringName, List<IGraphEdge>> _forwardAdjacency;
    private IGraphMetrics? _metrics;

    public FloorGraph(
        IReadOnlyList<IGraphNode> nodes,
        IReadOnlyList<IGraphEdge> edges,
        IGraphNode source,
        IGraphNode sink)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sink);

        foreach (var edge in edges)
        {
            if (edge.Provenance.Kind == EdgeProvenanceKind.Unset)
            {
                throw new ArgumentException(
                    $"Edge {edge.From.Id}:{edge.FromPort} -> {edge.To.Id}:{edge.ToPort} carries Unset provenance; every edge must be stamped by its generation pass before the graph is built.",
                    nameof(edges));
            }
        }

        var rooms = new HashSet<StringName>();
        foreach (var node in nodes)
        {
            rooms.Add(node.Id);
        }

        RequireRoom(rooms, source, "the source");
        RequireRoom(rooms, sink, "the sink");
        foreach (var edge in edges)
        {
            RequireRoom(rooms, edge.From, "an edge");
            RequireRoom(rooms, edge.To, "an edge");
        }

        this.Nodes = nodes;
        this.Edges = edges;
        this.Source = source;
        this.Sink = sink;
        this._forwardAdjacency = GraphAnalyzer.BuildForwardAdjacency(edges);
    }

    private static void RequireRoom(HashSet<StringName> rooms, IGraphNode node, string namedBy)
    {
        if (!rooms.Contains(node.Id))
        {
            throw new ArgumentException($"Room '{node.Id}' is named by {namedBy} but is not one of the graph's rooms.");
        }
    }

    public IReadOnlyList<IGraphNode> Nodes { get; }

    public IReadOnlyList<IGraphEdge> Edges { get; }

    public IGraphNode Source { get; }

    public IGraphNode Sink { get; }

    public IReadOnlyList<IGraphEdge> EdgesFrom(IGraphNode node) =>
        this._forwardAdjacency.TryGetValue(node.Id, out var list) ? list : EmptyEdges;

    public IGraphMetrics Metrics =>
        this._metrics ??= new GraphAnalyzer(this.Nodes, this.Edges, this.Source, this.Sink).Compute();

    #region Test Helpers
#if TOOLS
    /// <summary>Whether this graph's metrics have been worked out.</summary>
    internal bool HasMetricsForTest => this._metrics != null;
#endif
    #endregion
}
