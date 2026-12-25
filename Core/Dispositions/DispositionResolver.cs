namespace Jmodot.Core.Dispositions;

using System.Collections.Generic;
using Jmodot.Core.Identification;
using Jmodot.Implementation.Shared;

/// <summary>
///     Answers how one category stands toward another from a <see cref="DispositionTable" />, most specific
///     row first. The table is the data; this is the algorithm.
/// </summary>
/// <remarks>
///     The rows are read once, at construction. The observer's specificity dominates the target's; two
///     rows equal in specificity and priority warn. A <c>fallback</c> resolver makes this a layer over it:
///     any pair this table matches is decided here, however much more specific a fallback row is. A pair no
///     layer matches is Neutral.
/// </remarks>
public sealed class DispositionResolver
{
    private readonly List<DispositionEntry> _entries = new();
    private readonly DispositionResolver? _fallback;

    public DispositionResolver(DispositionTable table, DispositionResolver? fallback = null)
    {
        _fallback = fallback;
        foreach (var entry in table.Entries)
        {
            entry.ValidateRequiredExports();
            _entries.Add(entry);
        }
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
        var observer = query.Observer;
        var target = query.Target;
        var best = CategoryPairMatcher.SelectMostSpecific(
            _entries,
            observer,
            target,
            firstAxisDominates: true,
            keyA: e => e.Observer,
            keyB: e => e.Target,
            priority: e => e.Priority,
            name: e => e.ResourceName,
            onAmbiguousTie: (winner, challenger) => JmoLogger.Warning(this,
                $"Ambiguous disposition config: entries '{winner.ResourceName}' and '{challenger.ResourceName}' " +
                $"share equal specificity and priority for observer '{observer.CategoryName}' → " +
                $"target '{target.CategoryName}'. Resolved by name order; set distinct Priority to disambiguate."));

        if (best == null)
        {
            result = new DispositionResult(Disposition.Neutral, 1.0f);
            return false;
        }

        result = best.Rule.Evaluate(query);
        return true;
    }
}
