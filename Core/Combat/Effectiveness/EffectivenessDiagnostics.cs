namespace Jmodot.Core.Combat.Effectiveness;

using System.Collections.Generic;
using Jmodot.Core.Identification;

/// <summary>
///     Optional observability sink for <see cref="EffectivenessAlgorithm"/>: the distinct winning entries
///     (dedup-by-entry), the carried pair → entry selections, and whether any residual (equal-specificity
///     and -priority) tie was detected. The algorithm only ever APPENDS to a passed instance, so a
///     caller reusing one across resolutions must <see cref="Clear"/> it between calls or the lists
///     grow without bound.
/// </summary>
public sealed class EffectivenessDiagnostics
{
    /// <summary>True when two matching rows tied on specificity and priority, so the winner is arbitrary.</summary>
    public bool AmbiguousTie { get; set; }

    /// <summary>The distinct rows that won at least one carried category pair, in application order.</summary>
    public List<EffectivenessEntry> WinningEntries { get; } = new();

    /// <summary>One tuple per carried (attacker, defender) category pair that selected a row: the winning
    /// <c>Entry</c> and the <c>Attacker</c> and <c>Defender</c> categories that selected it.</summary>
    public List<(EffectivenessEntry Entry, Category Attacker, Category Defender)> SelectingPairs { get; } = new();

    /// <summary>Resets every field to its pre-resolution state so this instance can back another
    /// resolution. Retains list capacity — a per-hit caller reuses one instance and allocates nothing
    /// in steady state.</summary>
    public void Clear()
    {
        AmbiguousTie = false;
        WinningEntries.Clear();
        SelectingPairs.Clear();
    }
}
