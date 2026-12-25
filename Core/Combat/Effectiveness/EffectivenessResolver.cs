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
/// The resolver keeps its own list of the chart's rows, taken at construction. Each hit looks up the
/// <see cref="ICategoryWeightProvider"/> above each node as the tree stands then, so a node that changes
/// holder is weighed by the new one, and delegates to <see cref="EffectivenessAlgorithm"/>.
/// </summary>
public sealed class EffectivenessResolver : IEffectivenessResolver
{
    private readonly List<EffectivenessEntry> _entries;
    // Keyed by the provider, never by the node asked about: a node changes holder, a provider's delegate does not.
    private readonly ConditionalWeakTable<ICategoryWeightProvider, ProviderHandle> _providerHandles = new();

    // One reusable sink, cleared per resolution: hit resolution is main-thread and non-reentrant, and a
    // fresh instance per hit would allocate two lists on every collision in the game.
    private readonly EffectivenessDiagnostics _diagnostics = new();
    private readonly HashSet<(string Attacker, string Defender)> _reportedTies = new();

    /// <summary>Validates the chart and takes its rows.</summary>
    /// <exception cref="System.ArgumentNullException"><paramref name="chart"/> is null.</exception>
    /// <exception cref="Jmodot.Implementation.Shared.GodotExceptions.ResourceConfigurationException">The chart fails
    /// <see cref="EffectivenessChart.Validate"/>.</exception>
    public EffectivenessResolver(EffectivenessChart chart)
    {
        if (chart == null)
        {
            throw new System.ArgumentNullException(nameof(chart), "EffectivenessResolver requires a non-null EffectivenessChart.");
        }
        chart.Validate();
        _entries = new List<EffectivenessEntry>(chart.Entries);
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
        // property of this hit, so each pair is reported once, whatever the outcome was.
        foreach (var tie in _diagnostics.Ties)
        {
            if (!_reportedTies.Add((tie.Attacker.CategoryName, tie.Defender.CategoryName))) { continue; }

            JmoLogger.Warning(typeof(EffectivenessResolver),
                $"[Effectiveness] Ambiguous chart: {DescribeRow(tie.First)} and {DescribeRow(tie.Second)} match attacker " +
                $"'{tie.Attacker.CategoryName}' → defender '{tie.Defender.CategoryName}' at equal specificity and " +
                "priority; give them distinct Priority values.");
        }

        // Only a non-neutral resolution is an event. Neutral is the overwhelming majority of hits, and
        // logging it would bury the matchups this chart exists to make legible. Naming the winning
        // entries is what makes the line answerable — a bare multiplier cannot say which cell produced it.
        if (!Mathf.IsEqualApprox(scale, 1.0f) && JmoLogger.IsEnabled(LogLevel.Info))
        {
            JmoLogger.Info(typeof(EffectivenessResolver),
                $"[Effectiveness] {Describe(attacker)} → {Describe(defender)}: ×{scale:F2} via {DescribeWinners()}");
        }

        return scale;
    }

    private static string Describe(Identity? identity) => identity?.IdentityName ?? "<none>";

    private string DescribeRow(EffectivenessEntry entry)
        => $"row {_entries.IndexOf(entry)} ({entry.Attacker.CategoryName}, {entry.Defender.CategoryName})";

    /// <summary>Names the chart cells that produced the current resolution, in the order the algorithm
    /// applied them. Empty means no cell matched and the multiplier is the 1.0 identity.</summary>
    private string DescribeWinners()
    {
        if (_diagnostics.WinningEntries.Count == 0) { return "<no cell>"; }
        return string.Join(" · ", _diagnostics.WinningEntries.Select(
            e => $"{e.Attacker?.CategoryName}×{e.Defender?.CategoryName}={e.Multiplier:F2}{(e.Kind == EffectivenessCellKind.Immunity ? " (Immunity)" : "")}"));
    }

    /// <summary>The weight lookup of the <see cref="ICategoryWeightProvider"/> at or above
    /// <paramref name="node"/> now, never null: a null node, or one with no provider above it, weighs every
    /// category 1.0.</summary>
    private ProviderHandle ResolveProvider(Node? node)
    {
        if (node == null) { return s_intrinsic; }
        var provider = node.FindFirstAncestorOfType<ICategoryWeightProvider>(includeSelf: true);
        if (provider == null) { return s_intrinsic; }
        return _providerHandles.GetValue(provider, s_newHandle);
    }

    /// <summary>A resolved provider paired with its weight delegate, so the hot path allocates no
    /// method-group closure per hit.</summary>
    private sealed class ProviderHandle
    {
        internal ProviderHandle(ICategoryWeightProvider provider) => WeightOf = provider.GetWeight;

        internal Func<Category, float> WeightOf { get; }
    }

    private static readonly ProviderHandle s_intrinsic = new(new IntrinsicWeightProvider());

    private static readonly ConditionalWeakTable<ICategoryWeightProvider, ProviderHandle>.CreateValueCallback
        s_newHandle = provider => new ProviderHandle(provider);

    private sealed class IntrinsicWeightProvider : ICategoryWeightProvider
    {
        public float GetWeight(Category category) => 1.0f;
    }
}
