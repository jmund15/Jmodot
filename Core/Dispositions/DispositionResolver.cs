namespace Jmodot.Core.Dispositions;

using System;
using System.Collections.Generic;
using Jmodot.Core.Identification;
using Jmodot.Implementation.Shared;

/// <summary>
///     Answers how one category stands toward another from a <see cref="DispositionTable" />, most specific
///     row first. The table is the data; this is the algorithm.
/// </summary>
/// <remarks>
///     The rows are read once, at construction. The observer's specificity dominates the target's. The row
///     that wins a pair is worked out when the pair is first asked about, and again only after a category's
///     name or parents are assigned; two rows equal in specificity and priority warn, once for each pair.
///     A <c>fallback</c> resolver makes this a layer over it:
///     any pair this table matches is decided here, however much more specific a fallback row is. A pair no
///     layer matches is Neutral.
/// </remarks>
public sealed class DispositionResolver
{
    private readonly List<DispositionEntry> _entries = new();
    private readonly DispositionResolver? _fallback;

    // By reference: two categories may share a name and not a family, and a category equals its namesake.
    private readonly Dictionary<Category, Dictionary<Category, DispositionEntry?>> _winners =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(string Observer, string Target)> _reportedTies = new();
    private int _hierarchyVersion;

    /// <summary>Validates the table and takes its rows.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> is null.</exception>
    /// <exception cref="Jmodot.Implementation.Shared.GodotExceptions.ResourceConfigurationException">The table has an
    /// empty row, or a row with an empty slot.</exception>
    public DispositionResolver(DispositionTable table, DispositionResolver? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        table.ValidateRequiredExports();
        _fallback = fallback;
        _entries.AddRange(table.Entries);
    }

    public DispositionResult Resolve(in DispositionQuery query)
    {
        if (TryResolve(query, out var result)) { return result; }
        return _fallback?.Resolve(query) ?? new DispositionResult(Disposition.Neutral, 1.0f);
    }

    /// <summary>Asks this layer alone. Returns false (and a Neutral default) when no row of this table
    /// matches the pair, so a caller can decide whether to consult a lower layer.</summary>
    public bool TryResolve(in DispositionQuery query, out DispositionResult result)
    {
        var best = WinnerFor(query.Observer, query.Target);

        if (best == null)
        {
            result = new DispositionResult(Disposition.Neutral, 1.0f);
            return false;
        }

        result = best.Rule.Evaluate(query);
        return true;
    }

    private DispositionEntry? WinnerFor(Category observer, Category target)
    {
        if (_hierarchyVersion != Category.HierarchyVersion)
        {
            _winners.Clear();
            _hierarchyVersion = Category.HierarchyVersion;
        }

        if (!_winners.TryGetValue(observer, out var byTarget))
        {
            _winners[observer] = byTarget = new(ReferenceEqualityComparer.Instance);
        }

        if (!byTarget.TryGetValue(target, out var winner))
        {
            byTarget[target] = winner = SelectRow(observer, target);
        }

        return winner;
    }

    // Apart from WinnerFor, so that an answer already known allocates no closure.
    private DispositionEntry? SelectRow(Category observer, Category target)
        => CategoryPairMatcher.SelectMostSpecific(
            _entries,
            observer,
            target,
            firstAxisDominates: true,
            keyA: e => e.Observer,
            keyB: e => e.Target,
            priority: e => e.Priority,
            name: e => e.ResourceName,
            onAmbiguousTie: (first, second) => ReportTie(first, second, observer, target));

    private void ReportTie(DispositionEntry first, DispositionEntry second, Category observer, Category target)
    {
        if (!_reportedTies.Add((observer.CategoryName, target.CategoryName))) { return; }

        JmoLogger.Warning(this,
            $"Ambiguous disposition config: {Describe(first)} and {Describe(second)} match observer " +
            $"'{observer.CategoryName}' → target '{target.CategoryName}' at equal specificity and priority; " +
            "give them distinct Priority values.");
    }

    private string Describe(DispositionEntry entry)
        => $"row {_entries.IndexOf(entry)} ({entry.Observer.CategoryName}, {entry.Target.CategoryName})";
}
