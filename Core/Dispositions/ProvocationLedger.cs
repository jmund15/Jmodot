namespace Jmodot.Core.Dispositions;

using System.Collections.Generic;
using Jmodot.Core.Identification;
using Jmodot.Implementation.Shared;

/// <summary>
///     Who attacked whom. <see cref="ProvokedHostileRule" /> reads the instance a
///     <see cref="DispositionQuery" /> carries. Matched along the category hierarchy in both directions:
///     attacking a member of a narrower side provokes the whole family, and a family's grudge applies to
///     every narrower side. Instance-only: the owner decides how long a grudge lasts.
/// </summary>
public sealed class ProvocationLedger
{
    private readonly List<(Category Victim, Category Aggressor)> _records = new();

    public void RecordProvocation(Category? victim, Category? aggressor)
    {
        if (victim is null || aggressor is null) { return; }
        if (ContainsExact(victim, aggressor)) { return; }

        _records.Add((victim, aggressor));
        JmoLogger.Info(this,
            $"[Dispositions] Provocation recorded: '{victim.CategoryName}' now holds a grudge against '{aggressor.CategoryName}'.");
    }

    public bool IsProvoked(Category? observer, Category? target)
    {
        if (observer is null || target is null) { return false; }

        foreach (var (wronged, wrongdoer) in _records)
        {
            if (SharesLineage(observer, wronged) && SharesLineage(target, wrongdoer)) { return true; }
        }

        return false;
    }

    public void Clear()
    {
        if (_records.Count == 0) { return; }
        _records.Clear();
        JmoLogger.Info(this, "[Dispositions] Provocation ledger cleared.");
    }

    private bool ContainsExact(Category victim, Category aggressor)
        => _records.Exists(r => r.Victim.CategoryName == victim.CategoryName
                                && r.Aggressor.CategoryName == aggressor.CategoryName);

    private static bool SharesLineage(Category a, Category b)
        => CategoryPairMatcher.DistancesFrom(a).ContainsKey(b.CategoryName)
           || CategoryPairMatcher.DistancesFrom(b).ContainsKey(a.CategoryName);
}
