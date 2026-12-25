namespace Jmodot.Core.Combat.Effectiveness;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Identification;
using Jmodot.Implementation.Shared;

/// <summary>
/// <see cref="IEffectivenessResolver"/> implementation backed by an <see cref="EffectivenessChart"/>.
/// The chart is constructor-injected (no ambient registry lookup); the resolver snapshots the chart's
/// rows once at construction, so the per-hit cost is the row scan alone and never a Resource read
/// (Invariant 13, never cached on the shared <c>.tres</c>). Each hit resolves the attacker/defender
/// nodes once to an optional <see cref="ICategoryWeightProvider"/> (cached per node, delegate included,
/// so pooled/freed nodes never leak or go stale — a plain Dictionary would), then delegates to the pure
/// <see cref="EffectivenessAlgorithm"/>, which builds one category-distance map per carried category
/// rather than re-walking the hierarchy per candidate row.
/// </summary>
public sealed class EffectivenessResolver : IEffectivenessResolver
{
    private readonly List<EffectivenessEntry> _entries;
    private readonly ConditionalWeakTable<Node, ProviderHandle> _providerCache = new();

    // One reusable sink, cleared per resolution: hit resolution is main-thread and non-reentrant, and a
    // fresh instance per hit would allocate two lists on every collision in the game.
    private readonly EffectivenessDiagnostics _diagnostics = new();

    /// <summary>Snapshots the chart's non-null rows, validating each one's required exports; throws
    /// <see cref="System.ArgumentNullException"/> for a null chart.</summary>
    public EffectivenessResolver(EffectivenessChart chart)
    {
        if (chart == null)
        {
            throw new System.ArgumentNullException(nameof(chart), "EffectivenessResolver requires a non-null EffectivenessChart.");
        }
        _entries = new List<EffectivenessEntry>();
        foreach (var entry in chart.Entries)
        {
            if (entry == null) { continue; }
            entry.ValidateRequiredExports();
            _entries.Add(entry);
        }
    }

    /// <inheritdoc />
    /// <remarks>The result is the product of every winning cell's weighted multiplier (1.0 when no cell
    /// matches, 0.0 for an Immunity cell at full weight). A null node, or one with no
    /// <see cref="ICategoryWeightProvider"/> on its ancestor chain, weighs every category at the
    /// intrinsic 1.0.</remarks>
    public float Resolve(Identity attacker, Identity defender, Node? attackerNode, Node? defenderNode)
    {
        IReadOnlyList<Category> attackerCategories = (IReadOnlyList<Category>?)attacker?.Categories ?? [];
        IReadOnlyList<Category> defenderCategories = (IReadOnlyList<Category>?)defender?.Categories ?? [];
        var attackerProvider = ResolveProvider(attackerNode);
        var defenderProvider = ResolveProvider(defenderNode);

        _diagnostics.Clear();
        var scale = EffectivenessAlgorithm.Resolve(
            attackerCategories,
            defenderCategories,
            attackerProvider.WeightOf,
            defenderProvider.WeightOf,
            _entries,
            _diagnostics);

        // Two equally-specific, equally-prioritised cells means the chart cannot say which one applies,
        // so the resulting multiplier is arbitrary. That is an authoring defect in the chart, not a
        // property of this hit — report it whatever the outcome was.
        if (_diagnostics.AmbiguousTie)
        {
            JmoLogger.Warning(typeof(EffectivenessResolver),
                $"[Effectiveness] Ambiguous chart tie resolving {Describe(attacker)} → {Describe(defender)}; " +
                $"two cells match at equal specificity and priority. Split them with Priority.");
        }

        // Only a non-neutral resolution is an event. Neutral is the overwhelming majority of hits, and
        // logging it would bury the matchups this chart exists to make legible. Naming the winning
        // entries is what makes the line answerable — a bare multiplier cannot say which cell produced it.
        if (!Mathf.IsEqualApprox(scale, 1.0f))
        {
            JmoLogger.Info(typeof(EffectivenessResolver),
                $"[Effectiveness] {Describe(attacker)} → {Describe(defender)}: ×{scale:F2} via {DescribeWinners()}");
        }

        return scale;
    }

    private static string Describe(Identity? identity) => identity?.IdentityName ?? "<none>";

    /// <summary>Names the chart cells that produced the current resolution, in the order the algorithm
    /// applied them. Empty means no cell matched and the multiplier is the 1.0 identity.</summary>
    private string DescribeWinners()
    {
        if (_diagnostics.WinningEntries.Count == 0) { return "<no cell>"; }
        return string.Join(" · ", _diagnostics.WinningEntries.Select(
            e => $"{e.Attacker?.CategoryName}×{e.Defender?.CategoryName}={e.Multiplier:F2}{(e.Kind == EffectivenessCellKind.Immunity ? " (Immunity)" : "")}"));
    }

    /// <summary>Resolves <paramref name="node"/>'s owning <see cref="ICategoryWeightProvider"/> behind
    /// its cached weight delegate, never null: absence (null node, or no implementer on the ancestor
    /// chain) yields the intrinsic sentinel (weight 1.0). Only a FOUND provider is cached — absence is a
    /// statement about the node's position in the tree at one instant, and pooled nodes are resolved
    /// before they are parented, so caching it would pin the intrinsic answer onto a node that later
    /// acquires a real provider.</summary>
    private ProviderHandle ResolveProvider(Node? node)
    {
        if (node == null) { return s_intrinsic; }
        if (_providerCache.TryGetValue(node, out var cached)) { return cached; }
        var provider = node.FindFirstAncestorOfType<ICategoryWeightProvider>(includeSelf: true);
        if (provider == null) { return s_intrinsic; }
        var handle = new ProviderHandle(provider);
        _providerCache.Add(node, handle);
        return handle;
    }

    /// <summary>A resolved provider paired with its weight delegate, so the hot path allocates no
    /// method-group closure per hit.</summary>
    private sealed class ProviderHandle
    {
        internal ProviderHandle(ICategoryWeightProvider provider) => WeightOf = provider.GetWeight;

        internal Func<Category, float> WeightOf { get; }
    }

    private static readonly ProviderHandle s_intrinsic = new(new IntrinsicWeightProvider());

    private sealed class IntrinsicWeightProvider : ICategoryWeightProvider
    {
        public float GetWeight(Category category) => 1.0f;
    }
}
