namespace Jmodot.Core.Combat.Effectiveness;

using System;
using System.Collections.Generic;
using Jmodot.Core.Identification;

/// <summary>
///     Pure, CLR-testable core for the effectiveness chart's three-step resolution: minimal-reduction
///     with weight carry-forward, per-carried-pair most-specific-wins via the shared <see cref="CategoryPairMatcher"/>,
///     and multiply over distinct winning entries. No Godot object is allocated by this code — it reads the
///     passed-in categories and entries and does pure CLR math — so pure-Logic tests reach no engine allocation.
/// </summary>
public static class EffectivenessAlgorithm
{
    /// <summary>
    ///     Resolves the total effectiveness multiplier for an attacker×defender hit under the chart's rows.
    ///     Each side's carried categories are minimal-reduced (a strict-ancestor category is dropped, its
    ///     weight carried forward to the surviving descendant via max), then each carried pair selects the
    ///     most specific matching row (attacker-first, via <see cref="CategoryPairMatcher"/>), and the total
    ///     is the product over DISTINCT winning entries of <c>1 + (m − 1)·w_att·w_def</c>. An
    ///     <see cref="EffectivenessCellKind.Immunity"/> row uses <c>m = 0</c> (absolute when both sides'
    ///     selecting weights are 1.0, graded otherwise). Unauthored pairs contribute <c>1.0</c>. A null
    ///     category counts for nothing, and a weight is held between 0 and 1 (not a number reads as 0), so
    ///     rows with non-negative multipliers never produce a negative total.
    /// </summary>
    /// <remarks>
    ///     Each side supplies its OWN weight function: the two sides routinely carry the same
    ///     <see cref="Category"/> INSTANCE (Godot caches a <c>.tres</c> by path, so a Fire attacker and a
    ///     Fire defender share one object), so a caller passing one function for both reads the wrong
    ///     side's weight for every shared category.
    /// </remarks>
    public static float Resolve(
        IReadOnlyList<Category> attackerCategories,
        IReadOnlyList<Category> defenderCategories,
        Func<Category, float> attackerWeightOf,
        Func<Category, float> defenderWeightOf,
        IReadOnlyList<EffectivenessEntry> entries,
        EffectivenessDiagnostics? diagnostics = null)
    {
        var attackerCarried = ReduceWithCarryForward(attackerCategories, attackerWeightOf, out var attackerWeight);
        var defenderCarried = ReduceWithCarryForward(defenderCategories, defenderWeightOf, out var defenderWeight);

        // One hierarchy walk per carried category, reused by every candidate row. Built here rather than
        // inside the matcher so the cost is carried-categories, not carried × entries.
        var attackerDistances = BuildDistanceMaps(attackerCarried);
        var defenderDistances = BuildDistanceMaps(defenderCarried);

        var perEntryMaxAtt = new Dictionary<EffectivenessEntry, float>();
        var perEntryMaxDef = new Dictionary<EffectivenessEntry, float>();
        var winners = new List<EffectivenessEntry>();

        foreach (var a in attackerCarried)
        {
            foreach (var d in defenderCarried)
            {
                var entry = SelectWinner(entries, attackerDistances[a], defenderDistances[d],
                    onAmbiguousTie: (_, _) => { if (diagnostics != null) { diagnostics.AmbiguousTie = true; } });

                if (entry == null) { continue; }

                if (!perEntryMaxAtt.ContainsKey(entry))
                {
                    winners.Add(entry);
                    perEntryMaxAtt[entry] = float.MinValue;
                    perEntryMaxDef[entry] = float.MinValue;
                }
                if (attackerWeight[a] > perEntryMaxAtt[entry]) { perEntryMaxAtt[entry] = attackerWeight[a]; }
                if (defenderWeight[d] > perEntryMaxDef[entry]) { perEntryMaxDef[entry] = defenderWeight[d]; }

                diagnostics?.SelectingPairs.Add((entry, a, d));
            }
        }

        float total = 1.0f;
        foreach (var entry in winners)
        {
            float w = perEntryMaxAtt[entry] * perEntryMaxDef[entry];
            float m = entry.Kind == EffectivenessCellKind.Immunity ? 0.0f : entry.Multiplier;
            total *= 1.0f + (m - 1.0f) * w;
            diagnostics?.WinningEntries.Add(entry);
        }
        return total;
    }

    /// <summary>
    ///     The single most-specific-wins selection over the chart's rows for one (attacker, defender)
    ///     category pair, or null when no row matches. Both the runtime resolution and the editor grid
    ///     call this, so the grid cannot render a different winner than combat resolves — the argument
    ///     set has two same-typed key selectors, and a swap or a drift would compile cleanly.
    /// </summary>
    internal static EffectivenessEntry? SelectWinner(
        IReadOnlyList<EffectivenessEntry> entries,
        Category attackerCategory,
        Category defenderCategory,
        Action<EffectivenessEntry, EffectivenessEntry>? onAmbiguousTie = null)
        => SelectWinner(
            entries,
            CategoryPairMatcher.DistancesFrom(attackerCategory),
            CategoryPairMatcher.DistancesFrom(defenderCategory),
            onAmbiguousTie);

    /// <summary>The same selection over pre-built distance maps — the resolution hot path's entry point.</summary>
    internal static EffectivenessEntry? SelectWinner(
        IReadOnlyList<EffectivenessEntry> entries,
        IReadOnlyDictionary<string, int> attackerDistances,
        IReadOnlyDictionary<string, int> defenderDistances,
        Action<EffectivenessEntry, EffectivenessEntry>? onAmbiguousTie = null)
        => CategoryPairMatcher.SelectMostSpecific(
            entries,
            attackerDistances,
            defenderDistances,
            firstAxisDominates: true,
            keyA: e => e.Attacker,
            keyB: e => e.Defender,
            priority: e => e.Priority,
            name: e => e.ResourceName,
            onAmbiguousTie: (priorBest, challenger) => onAmbiguousTie?.Invoke(priorBest, challenger));

    private static Dictionary<Category, IReadOnlyDictionary<string, int>> BuildDistanceMaps(IReadOnlyList<Category> categories)
    {
        var maps = new Dictionary<Category, IReadOnlyDictionary<string, int>>();
        foreach (var category in categories)
        {
            maps[category] = CategoryPairMatcher.DistancesFrom(category);
        }
        return maps;
    }

    private static List<Category> ReduceWithCarryForward(
        IReadOnlyList<Category> carried,
        Func<Category, float> weightOf,
        out Dictionary<Category, float> weightBySurvivor)
    {
        var dropped = new HashSet<Category>();
        for (int i = 0; i < carried.Count; i++)
        {
            var c = carried[i];
            if (c == null) { continue; }
            for (int j = 0; j < carried.Count; j++)
            {
                if (i == j || carried[j] == null) { continue; }
                if (IsStrictAncestor(c, carried[j]))
                {
                    dropped.Add(c);
                    break;
                }
            }
        }

        var survivors = new List<Category>();
        var weight = new Dictionary<Category, float>();
        foreach (var c in carried)
        {
            if (c == null || dropped.Contains(c)) { continue; }

            survivors.Add(c);
            float w = ClampedWeight(weightOf, c);
            foreach (var ancestor in carried)
            {
                if (ancestor == null || ancestor == c) { continue; }
                if (!dropped.Contains(ancestor)) { continue; }
                if (!IsStrictAncestor(ancestor, c)) { continue; }
                float wa = ClampedWeight(weightOf, ancestor);
                if (wa > w) { w = wa; }
            }
            weight[c] = w;
        }

        weightBySurvivor = weight;
        return survivors;
    }

    // The weight function is a game's own. Outside 0..1 a factor can turn negative, and two of those multiply
    // into a bonus.
    private static float ClampedWeight(Func<Category, float> weightOf, Category category)
    {
        float weight = weightOf(category);
        return weight > 0f ? Math.Min(weight, 1f) : 0f;
    }

    private static bool IsStrictAncestor(Category ancestor, Category descendant)
    {
        return descendant.CategoryName != ancestor.CategoryName && descendant.IsOrDescendsFrom(ancestor);
    }
}
