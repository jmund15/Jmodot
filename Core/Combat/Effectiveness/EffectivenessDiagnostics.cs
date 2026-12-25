namespace Jmodot.Core.Combat.Effectiveness;

using System.Collections.Generic;
using Jmodot.Core.Identification;

/// <summary>
///     Optional observability sink for <see cref="EffectivenessAlgorithm"/>: the distinct winning entries
///     (dedup-by-entry), the carried pair → entry selections, and the residual (equal-specificity and
///     -priority) ties. The algorithm only ever APPENDS to a passed instance, so a
///     caller reusing one across resolutions must <see cref="Clear"/> it between calls or the lists
///     grow without bound.
/// </summary>
public sealed class EffectivenessDiagnostics
{
    /// <summary>One tuple per carried category pair whose best rows tied on specificity and priority, so that the
    /// winner between <c>First</c> and <c>Second</c> is arbitrary.</summary>
    public List<(EffectivenessEntry First, EffectivenessEntry Second, Category Attacker, Category Defender)> Ties { get; } = new();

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
        Ties.Clear();
        WinningEntries.Clear();
        SelectingPairs.Clear();
    }
}
