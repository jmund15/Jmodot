namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Implementation.ProcGen.Spatial;

/// <summary>
///     The mutable floor-graph builder the generator (P3a.6) drives to incrementally construct a
///     floor. HAS-A the shipped immutable kernel types (<see cref="GraphNode" /> / <see cref="GraphEdge" />)
///     — it is NOT itself an <see cref="IFloorGraph" />; <see cref="ToFloorGraph" /> produces one on demand.
///     Plain CLR (no Godot base): no rules or config live here. It also answers where each room sits.
///     <para>
///         Determinism discipline: all membership / duplicate / open-port detection is by ordered linear
///         value-scan (never a reference-keyed <see cref="HashSet{T}" />), mirroring the shipped
///         GraphAnalyzer. Floor scale is &lt;100 nodes, so O(N)/O(E) scans are free.
///     </para>
/// </summary>
internal sealed class PartialGraph : IGraphView
{
    // ASCII unit separator U+001F — same delimiter discipline as GraphSignature/CandidateSlot, so a
    // SplitEdge-derived node id can never have its segment boundary forged by id content.
    private const char IdSep = (char)0x1F;

    private readonly List<GraphNode> _nodes = new();
    private readonly List<GraphEdge> _edges = new();

    private GraphNode? _source;
    private GraphNode? _sink;

    // Lazily-built, cached metrics snapshot. Null = stale/uncomputed; rebuilt on demand once a spine
    // exists. Nulled by Invalidate() from every topology mutation.
    private IGraphMetrics? _snapshot;

    // Test-injected metrics override. When non-null it wins over the real snapshot regardless of spine
    // state (lets rule tests drive PartialGraph pre-spine). Only ever set under #if TOOLS.
    private IGraphMetrics? _mockMetrics;

    private readonly ILayoutSession? _layout;

    // Where each room with a size would sit by its doors alone; made once, when it joins.
    private readonly Dictionary<StringName, CellPlacement> _guesses = new();

    /// <param name="layout">Where rooms really sit, for the rules that ask; null when nothing lays this graph.</param>
    internal PartialGraph(ILayoutSession? layout = null)
    {
        this._layout = layout;
    }

    public IReadOnlyList<GraphNode> Nodes => this._nodes;

    public IReadOnlyList<GraphEdge> Edges => this._edges;

    IReadOnlyList<IGraphNode> IGraphView.Nodes => this._nodes;

    IReadOnlyList<IGraphEdge> IGraphView.Edges => this._edges;

    public int NodeCount => this._nodes.Count;

    public IGraphNode? Source => this._source;

    public IGraphNode? Sink => this._sink;

    public bool HasSpineEndpoints => this._source != null && this._sink != null;

    /// <summary>Caller allocates the id (determinism); throws on a duplicate id (id-keyed adjacency
    /// would silently collide downstream).</summary>
    internal GraphNode AddNode(StringName id, INodeTemplate template)
    {
        if (this.FindNodeById(id) != null)
        {
            throw new ArgumentException($"A node with id '{id}' already exists; node ids must be graph-unique.", nameof(id));
        }

        var node = new GraphNode(id, template);
        this._nodes.Add(node);
        if (this._nodes.Count == 1 && template is ISpatialNodeTemplate entrance)
        {
            this._guesses[id] = new CellPlacement(Vector3I.Zero, YawQuadrant.Yaw0, entrance.FootprintCells);
        }

        this.Invalidate();
        return node;
    }

    /// <summary>Connects two member nodes, bridging each <see cref="IGraphPort" /> to its
    /// <see cref="IGraphPort.Name" /> (the kernel <see cref="GraphEdge" /> stores port-names). Rejects a
    /// re-bind of an already-bound port (ports are single-use) and any non-member endpoint.</summary>
    internal GraphEdge Connect(
        GraphNode from,
        IGraphPort fromPort,
        GraphNode to,
        IGraphPort toPort,
        bool gated = false,
        EdgeTraversal traversal = EdgeTraversal.Bidirectional,
        EdgeProvenance provenance = default)
    {
        this.RequireMember(from, nameof(from));
        this.RequireMember(to, nameof(to));

        if (!this.IsPortOpen(from.Id, fromPort.Name))
        {
            throw new ArgumentException(
                $"Port {from.Id}:{fromPort.Name} is already bound; ports are single-use.", nameof(fromPort));
        }

        if (!this.IsPortOpen(to.Id, toPort.Name))
        {
            throw new ArgumentException(
                $"Port {to.Id}:{toPort.Name} is already bound; ports are single-use.", nameof(toPort));
        }

        var edge = new GraphEdge(from, fromPort.Name, to, toPort.Name, gated, traversal, provenance);
        this._edges.Add(edge);
        this.Guess(from, fromPort, to, toPort);
        this.Invalidate();
        return edge;
    }

    /// <summary>Splits a member edge by inserting a node mid-edge: removes the original, appends
    /// <c>from → [new]</c> then <c>[new] → to</c>. Outer faces keep the original edge's ports; inner
    /// faces use <paramref name="insert" />.Ports[0] (toward From) and Ports[1] (toward To) — throws if
    /// fewer than 2 ports. Gated/Traversal/Provenance are inherited by both halves.</summary>
    internal GraphNode SplitEdge(GraphEdge edge, INodeTemplate insert)
    {
        var idx = this.IndexOfEdge(edge);
        if (idx < 0)
        {
            throw new ArgumentException("Edge is not a member of this graph.", nameof(edge));
        }

        if (insert.Ports.Count < 2)
        {
            throw new ArgumentException(
                "Split-insert template must expose at least 2 ports (Ports[0] faces From, Ports[1] faces To).", nameof(insert));
        }

        var newId = new StringName(
            $"split{IdSep}{edge.From.Id}{IdSep}{edge.FromPort}{IdSep}{edge.To.Id}{IdSep}{edge.ToPort}");
        if (this.FindNodeById(newId) != null)
        {
            throw new ArgumentException($"Splitting this edge would produce a duplicate node id '{newId}'.", nameof(edge));
        }

        var inserted = new GraphNode(newId, insert);
        var firstHalf = new GraphEdge(edge.From, edge.FromPort, inserted, insert.Ports[0].Name, edge.IsGated, edge.Traversal, edge.Provenance);
        var secondHalf = new GraphEdge(inserted, insert.Ports[1].Name, edge.To, edge.ToPort, edge.IsGated, edge.Traversal, edge.Provenance);

        this._nodes.Add(inserted);
        this._edges.RemoveAt(idx);
        this._edges.Add(firstHalf);
        this._edges.Add(secondHalf);
        this.Guess(edge.From, edge.From.Template.Ports.First(port => port.Name == edge.FromPort), inserted, insert.Ports[0]);

        this.Invalidate();
        return inserted;
    }

    /// <summary>Commits the spine Source. Throws on re-commit (lifecycle) or a non-member node (a
    /// non-member endpoint yields -1 distances downstream).</summary>
    internal void SetSource(GraphNode node)
    {
        if (this._source != null)
        {
            throw new InvalidOperationException("Source has already been committed.");
        }

        this.RequireMember(node, nameof(node));
        this._source = node;
    }

    /// <summary>Commits the spine Sink. Throws on re-commit (lifecycle) or a non-member node.</summary>
    internal void SetSink(GraphNode node)
    {
        if (this._sink != null)
        {
            throw new InvalidOperationException("Sink has already been committed.");
        }

        this.RequireMember(node, nameof(node));
        this._sink = node;
    }

    /// <summary>Returns cached metrics over the current topology. <c>false</c> (uncached) until a spine
    /// exists, unless a test mock is injected (which wins regardless of spine). Builds lazily via
    /// <see cref="ToFloorGraph" /> and caches until the next topology mutation invalidates it.</summary>
    public bool TryGetMetrics(out IGraphMetrics metrics)
    {
        if (this._mockMetrics != null)
        {
            metrics = this._mockMetrics;
            return true;
        }

        if (!this.HasSpineEndpoints)
        {
            metrics = null!;
            return false;
        }

        this._snapshot ??= this.ToFloorGraph().Metrics;
        metrics = this._snapshot;
        return true;
    }

    /// <inheritdoc />
    public bool TryGetPlacement(StringName room, out CellPlacement placement)
        => this._layout?.TryGetPlacement(room, out placement) == true || this._guesses.TryGetValue(room, out placement);

    /// <summary>An append-position snapshot for <see cref="RollbackTo" /> — opaque node/edge counts.</summary>
    internal readonly record struct GraphCheckpoint(int NodeCount, int EdgeCount);

    /// <summary>Captures the current append position so a tentatively-committed decoration (loop/branch)
    /// can be undone if the embedder rejects it. Source/Sink are committed during the spine — before any
    /// decoration checkpoint — so rollback never strands a terminal.</summary>
    internal GraphCheckpoint Checkpoint() => new(this._nodes.Count, this._edges.Count);

    /// <summary>Truncates every node/edge appended since <paramref name="checkpoint" />, restoring the
    /// builder to that exact state. Edges drop before nodes so no edge ever dangles mid-rollback.</summary>
    internal void RollbackTo(GraphCheckpoint checkpoint)
    {
        if (checkpoint.NodeCount < 0 || checkpoint.NodeCount > this._nodes.Count ||
            checkpoint.EdgeCount < 0 || checkpoint.EdgeCount > this._edges.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(checkpoint), "Checkpoint is not a prefix of the current builder state.");
        }

        for (int i = checkpoint.NodeCount; i < this._nodes.Count; i++)
        {
            this._guesses.Remove(this._nodes[i].Id);
        }

        this._edges.RemoveRange(checkpoint.EdgeCount, this._edges.Count - checkpoint.EdgeCount);
        this._nodes.RemoveRange(checkpoint.NodeCount, this._nodes.Count - checkpoint.NodeCount);
        this.Invalidate();
    }

    /// <summary>Materializes an immutable <see cref="FloorGraph" /> from the current builder state. Throws
    /// until both endpoints are committed. Copies the internal lists defensively — <see cref="FloorGraph" />
    /// does not copy, so aliasing would let later builder mutation corrupt the produced graph.</summary>
    public FloorGraph ToFloorGraph()
    {
        if (!this.HasSpineEndpoints)
        {
            throw new InvalidOperationException(
                "Cannot build a FloorGraph before both Source and Sink are committed (HasSpineEndpoints is false).");
        }

        return new FloorGraph(
            new List<IGraphNode>(this._nodes),
            new List<IGraphEdge>(this._edges),
            this._source!,
            this._sink!);
    }

    /// <summary>Ordered placement candidates: for each node (in insertion order) each OPEN port (in
    /// template order) as a <see cref="PortSlot" />, then each edge (in insertion order) as an
    /// <see cref="EdgeSplitSlot" />. A port is open when no edge references <c>(node.Id, port.Name)</c> as
    /// an endpoint (single-use). Pure insertion-derived order — no hashing — so the sequence is
    /// deterministic.</summary>
    public IReadOnlyList<CandidateSlot> EnumerateSlots()
    {
        var slots = new List<CandidateSlot>();

        foreach (var node in this._nodes)
        {
            foreach (var port in node.Template.Ports)
            {
                if (this.IsPortOpen(node.Id, port.Name))
                {
                    slots.Add(new PortSlot(node, port));
                }
            }
        }

        foreach (var edge in this._edges)
        {
            slots.Add(new EdgeSplitSlot(edge));
        }

        return slots;
    }

    private bool IsPortOpen(StringName nodeId, StringName portName)
    {
        foreach (var e in this._edges)
        {
            if ((e.From.Id == nodeId && e.FromPort == portName) ||
                (e.To.Id == nodeId && e.ToPort == portName))
            {
                return false;
            }
        }

        return true;
    }

    private void Invalidate() => this._snapshot = null;

    // A room is guessed from the door it joins of the room it joins. A join that closes a loop gives the loop's last room
    // a second neighbour, and the room is guessed from whichever of the two joined first: that keeps a loop's end beside
    // the main path it returns to.
    private void Guess(IGraphNode from, IGraphPort fromPort, IGraphNode to, IGraphPort toPort)
    {
        if (this._guesses.ContainsKey(to.Id))
        {
            IGraphNode? before = this._edges.FirstOrDefault(edge => edge.To.Id == from.Id)?.From;
            if (before == null || this.JoinOrder(to) >= this.JoinOrder(before))
            {
                return;
            }

            this._guesses.Remove(from.Id);
            (from, fromPort, to, toPort) = (to, toPort, from, fromPort);
        }

        if (to.Template is not ISpatialNodeTemplate room)
        {
            return;
        }

        this.TryGetPlacement(from.Id, out CellPlacement at);
        CellPose? abutting = from.Template is ISpatialNodeTemplate joined && fromPort is ISpatialPort a && toPort is ISpatialPort b
            ? SpatialPoseMath.AbutPose(new CellPose(at.OriginCells, at.Yaw), joined.FootprintCells, a, b, room.FootprintCells)
            : null;

        // Doors that cannot face each other still get an answer: the place of the room joined.
        CellPose pose = abutting ?? new CellPose(at.OriginCells, YawQuadrant.Yaw0);
        this._guesses[to.Id] = new CellPlacement(pose.Origin, pose.Yaw, SpatialPoseMath.RotateSize(room.FootprintCells, pose.Yaw));
    }

    #region Test Helpers
#if TOOLS
    /// <summary>Injects (or, with <c>null</c>, clears) a metrics mock that <see cref="TryGetMetrics" />
    /// returns regardless of spine state — lets rule tests drive PartialGraph before a spine exists.</summary>
    internal void SetMetricsForTest(IGraphMetrics? metrics) => this._mockMetrics = metrics;

    /// <summary>Whether the current topology's metrics have been worked out.</summary>
    internal bool HasMetricsSnapshotForTest => this._snapshot != null;
#endif
    #endregion

    private int JoinOrder(IGraphNode room) => this._nodes.FindIndex(node => node.Id == room.Id);

    private GraphNode? FindNodeById(StringName id)
    {
        foreach (var n in this._nodes)
        {
            if (n.Id == id)
            {
                return n;
            }
        }

        return null;
    }

    private int IndexOfEdge(GraphEdge edge) => this._edges.IndexOf(edge);

    private void RequireMember(GraphNode node, string paramName)
    {
        if (!this._nodes.Contains(node))
        {
            throw new ArgumentException($"Node '{node.Id}' is not a member of this graph.", paramName);
        }
    }
}
