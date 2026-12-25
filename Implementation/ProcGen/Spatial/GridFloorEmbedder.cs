namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Implementation.ProcGen.Graph;
using Jmodot.Implementation.Shared.GodotExceptions;

/// <summary>
///     RNG-free deterministic grid embedder (design-se §4). One search places every room, each beside a room already
///     there, with conflict-directed backjump under the repair budget: biconnected blocks come first
///     (most-constrained-first), then the rest of the tree. An edge of a block may move to other doors; a tree edge
///     keeps the doors the graph names. Pose enumeration order is pinned and part of the
///     determinism contract: faces in template-port order, ascending slide offsets, Yaw0/90/180/270,
///     insertion-ordered occupancy, FNV content-derived tie-breaks. Coordinates are search-relative
///     until emission, where the layout normalizes to the envelope's min corner — envelope
///     violations are therefore SIZE checks during search (translation-invariant).
/// </summary>
public sealed class GridFloorEmbedder : IFloorEmbedder
{
    public FloorEmbedResult Embed(
        IFloorGraph topology,
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        ConnectorRules rules)
    {
        ValidateEmbedArgs(topology, envelope, settings);
        var infos = NodeInfo.BuildAll(topology);
        var state = NewState(topology, envelope, settings, rules);
        FloorEmbedResult? failure = PlaceAll(topology, infos, state);
        return Capture(failure ?? LayoutResult.From(topology, infos, state), state);
    }

    /// <inheritdoc />
    public IFloorLayoutSession BeginSession(GeometryEnvelope envelope, EmbedderSettings settings, ConnectorRules rules)
        => new LayoutSession(this, envelope, settings, rules);

    /// <summary>
    ///     Frozen-spine progressive seam (Design A): embeds a backbone sub-graph alone and returns its
    ///     populated <see cref="SearchState" /> — every backbone node carries a fixed pose + occupancy
    ///     unless the backbone does not fully place, in which case <see cref="SearchState.BackboneFailure" />
    ///     holds the typed failure and the state is a partial frame that <see cref="Extend" /> refuses.
    ///     Pair with <see cref="Extend" />, which resumes from this state to place loop/branch
    ///     decorations WITHOUT moving the frozen backbone (the placement order skips nodes already in
    ///     <c>state.Poses</c>). Lets the generator commit only geometry it has validated against the
    ///     real grid instead of re-rolling the whole topology on an embed miss.
    /// </summary>
    internal SearchState BuildState(
        IFloorGraph backbone,
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        ConnectorRules rules)
    {
        ValidateEmbedArgs(backbone, envelope, settings);
        var infos = NodeInfo.BuildAll(backbone);
        var state = NewState(backbone, envelope, settings, rules);
        state.BackboneFailure = PlaceAll(backbone, infos, state);
        return state;
    }

    /// <summary>
    ///     Resumes a frozen <paramref name="state" /> (from <see cref="BuildState" />) to embed the
    ///     FULL graph: backbone poses are reused unchanged (skipped by the placement order), only the
    ///     decoration nodes are searched, and the budget is <paramref name="budget" /> when given, else re-sized to the
    ///     full graph. Returns the
    ///     complete layout, or the typed failure if a decoration cannot be placed on the frozen frame. A state whose
    ///     backbone did not fully place returns that <see cref="SearchState.BackboneFailure" /> untouched.
    ///     <paramref name="fullGraph" /> MUST share node/edge INSTANCES with the backbone handed to
    ///     <see cref="BuildState" /> — edge bindings are identity-keyed, so a freshly-rebuilt graph
    ///     with equal ids but different instances loses the frozen bindings. The generator satisfies
    ///     this by construction (both are ToFloorGraph snapshots of the same growing PartialGraph).
    /// </summary>
    internal FloorEmbedResult Extend(
        SearchState state,
        IFloorGraph fullGraph,
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        int? budget = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.BackboneFailure.HasValue)
        {
            return state.BackboneFailure.Value;
        }

        ValidateEmbedArgs(fullGraph, envelope, settings);
        var infos = NodeInfo.BuildAll(fullGraph);
        state.Budget = budget ?? ResolveEffectiveBudget(fullGraph, settings);
#if TOOLS
        this.LastGrantedBudget = state.Budget;
#endif
        state.FrozenNodes.Clear();
        foreach (StringName placed in state.Poses.Keys)
        {
            state.FrozenNodes.Add(placed);
        }

        FloorEmbedResult? failure = PlaceAll(fullGraph, infos, state);
        return Capture(failure ?? LayoutResult.From(fullGraph, infos, state), state);
    }

    private static void ValidateEmbedArgs(IFloorGraph topology, GeometryEnvelope envelope, EmbedderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.RepairBudget <= 0)
        {
            throw new ResourceConfigurationException(
                $"EmbedderSettings.RepairBudget must be positive; got {settings.RepairBudget}.", settings);
        }

        if (settings.TrialRepairBudget <= 0)
        {
            throw new ResourceConfigurationException(
                $"EmbedderSettings.TrialRepairBudget must be positive; got {settings.TrialRepairBudget}.", settings);
        }

        envelope.Validate();
    }

    private static SearchState NewState(
        IFloorGraph topology,
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        ConnectorRules rules)
        => new SearchState(ResolveEffectiveBudget(topology, settings), envelope.SizeCells, rules);

    private static int ResolveEffectiveBudget(IFloorGraph topology, EmbedderSettings settings)
    {
        int loopEdges = 0;
        foreach (IGraphEdge edge in topology.Edges)
        {
            if (edge.Provenance.Kind == EdgeProvenanceKind.Loop)
            {
                loopEdges++;
            }
        }

        return ResolveBudget(
            settings.DynamicBudget, settings.RepairBudget, settings.BudgetBase, settings.BudgetPerNode,
            settings.BudgetPerLoopEdge, settings.MaxBudget, topology.Nodes.Count, loopEdges);
    }

    // Places whatever is NOT already placed in `state` — the one shared placement core behind Embed (fresh state) and
    // Extend (state pre-seeded with frozen backbone poses).
    private static FloorEmbedResult? PlaceAll(IFloorGraph topology, Dictionary<StringName, NodeInfo> infos, SearchState state)
    {
        var decomposition = BlockExtractor.Extract(topology);
        foreach (IGraphEdge treeEdge in decomposition.TreeEdges)
        {
            state.ReservedPorts.Add((treeEdge.From.Id, treeEdge.FromPort));
            state.ReservedPorts.Add((treeEdge.To.Id, treeEdge.ToPort));
        }

        List<GraphBlock> blocks = PlacementOrder.OrderBlocks(decomposition.Blocks).ToList();
        foreach (GraphBlock block in blocks)
        {
            FloorEmbedResult? parityFailure = ClosureCheck.Check(block, infos, state);
            if (parityFailure != null)
            {
                return parityFailure;
            }
        }

        var keptDoors = new HashSet<IGraphEdge>(decomposition.TreeEdges);
        return RunSearch(PlacementOrder.Search(topology, blocks, infos, state), keptDoors, infos, state);
    }

#region Test Helpers
#if TOOLS
    internal IReadOnlyList<StringName>? LastPlacementTrace { get; private set; }

    /// <summary>How many times the last <see cref="Embed" /> or <see cref="Extend" /> reached <see cref="ConnectorSolver.Solve" />.</summary>
    internal int LastConnectorSolveCalls { get; private set; }

    /// <summary>The repair budget the last <see cref="Extend" /> started its search with.</summary>
    internal int LastGrantedBudget { get; private set; }
#endif
#endregion

    private FloorEmbedResult Capture(FloorEmbedResult result, SearchState state)
    {
#if TOOLS
        this.LastPlacementTrace = state.PlacementOrder.ToList();
        this.LastConnectorSolveCalls = state.ConnectorSolveCalls;
#endif
        return result;
    }

    private sealed class Frame
    {
        internal Frame(StringName nodeId, List<RoomCandidate> candidates)
        {
            this.NodeId = nodeId;
            this.Candidates = candidates;
        }

        internal StringName NodeId { get; }

        internal List<RoomCandidate> Candidates { get; }

        internal int Cursor { get; set; }

        internal RoomCandidate? Applied { get; set; }
    }

    // ---- the deterministic DFS ----

    // A failed search names the deepest room that had nowhere to go: backtracking itself ends on the first room.
    private static FloorEmbedResult? RunSearch(
        List<StringName> order,
        IReadOnlySet<IGraphEdge> keptDoors,
        Dictionary<StringName, NodeInfo> infos,
        SearchState state)
    {
        var frames = new List<Frame>();
        int depth = 0;
        int stuckDepth = -1;
        EmbedFailureCause stuckCause = EmbedFailureCause.NoBinding;
        while (depth < order.Count)
        {
            if (frames.Count == depth)
            {
                frames.Add(new Frame(order[depth], RoomCandidates.Generate(order[depth], keptDoors, infos, state)));
                if (frames[depth].Candidates.Count == 0 && depth >= stuckDepth)
                {
                    stuckDepth = depth;
                    stuckCause = state.LastConflictCause;
                }
            }

            Frame frame = frames[depth];
            bool advanced = false;
            while (frame.Cursor < frame.Candidates.Count)
            {
                RoomCandidate candidate = frame.Candidates[frame.Cursor];
                frame.Cursor++;
                state.Apply(frame.NodeId, candidate, infos);
                frame.Applied = candidate;
                advanced = true;
                break;
            }

            if (advanced)
            {
                depth++;
                continue;
            }

            frames.RemoveAt(depth);
            if (depth == 0)
            {
                return FloorEmbedResult.Failure(stuckCause, order[stuckDepth]);
            }

            // Conflict-directed backjump: return to the failing node's own most recent constraint
            // (the deepest placed NEIGHBOR frame), never chronologically through unrelated
            // branches — intermediate frames are unwound and will re-place after the repair.
            int culprit = CulpritDepth(order, depth, frame.NodeId, infos);
            for (int k = depth - 1; k >= culprit; k--)
            {
                Frame unwound = frames[k];
                state.Undo(unwound.NodeId, unwound.Applied!, infos);
                unwound.Applied = null;
                if (k > culprit)
                {
                    frames.RemoveAt(k);
                }
            }

            depth = culprit;
            state.Budget--;
            if (state.Budget <= 0)
            {
                return FloorEmbedResult.Failure(stuckCause, order[stuckDepth]);
            }
        }

        return null;
    }

    private static int CulpritDepth(List<StringName> order, int failedDepth, StringName failedNode, Dictionary<StringName, NodeInfo> infos)
    {
        var neighbors = infos[failedNode].Edges
            .Select(e => NodeInfo.OtherEnd(e, failedNode))
            .ToHashSet();
        for (int j = failedDepth - 1; j >= 0; j--)
        {
            if (neighbors.Contains(order[j]))
            {
                return j;
            }
        }

        return failedDepth - 1;
    }

    /// <summary>
    ///     Resolves the effective repair budget for a topology. With <paramref name="dynamic" /> off,
    ///     returns <paramref name="manualBudget" /> verbatim. With it on, scales by the floor's node +
    ///     loop-edge count (the two drivers of backjump cost — placements and closure constraints),
    ///     clamped to <c>[manualBudget, maxBudget]</c> and never below 1, so a degenerate (e.g.
    ///     negative) coefficient can never yield the non-positive budget the embedder rejects at entry.
    /// </summary>
    internal static int ResolveBudget(
        bool dynamic, int manualBudget, int budgetBase, int perNode, int perLoopEdge,
        int maxBudget, int nodeCount, int loopEdgeCount)
    {
        if (!dynamic)
        {
            return manualBudget;
        }

        long computed = (long)budgetBase + ((long)perNode * nodeCount) + ((long)perLoopEdge * loopEdgeCount);
        int floor = Math.Max(1, manualBudget);
        int ceiling = Math.Max(floor, maxBudget);
        return (int)Math.Clamp(computed, floor, ceiling);
    }
}
