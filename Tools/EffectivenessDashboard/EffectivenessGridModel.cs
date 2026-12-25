namespace Jmodot.Tools.EffectivenessDashboard;

using System;
using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.Combat.Effectiveness;
using Jmodot.Core.Identification;
using Jmodot.Implementation.Shared;

/// <summary>
///     How a grid cell's value is sourced relative to the chart. AUTHORED = a direct
///     (Attacker, Defender) row exists; INHERITED = the most-specific winner is an ancestor's row
///     on either side; DEFAULT = no row and no ancestor coverage (the 1.0 resolution default).
/// </summary>
public enum GridCellProvenance
{
    Authored,
    InheritedFromAncestor,
    Default,
}

/// <summary>One cell in the two-axis effectiveness grid. <paramref name="Winner"/> is the row that decides it, or null
/// where no row covers the pair.</summary>
public sealed record GridCell(
    Category Attacker,
    Category Defender,
    float Multiplier,
    EffectivenessCellKind Kind,
    GridCellProvenance Provenance,
    EffectivenessEntry? Winner = null);

/// <summary>
///     Editor-facing read path over the effectiveness chart. Builds the two-axis cell matrix — AUTHORED /
///     INHERITED-from-ancestor / DEFAULT-1.0 provenance per pair, Kind carried from the typed field.
///     The classification reuses
///     <see cref="EffectivenessAlgorithm.SelectWinner(IReadOnlyList{EffectivenessEntry}, Category, Category, Action{EffectivenessEntry, EffectivenessEntry})"/>,
///     the same most-specific-wins core the runtime <c>EffectivenessResolver</c> delegates to, so the
///     grid is a second consumer of the resolution rule without re-implementing it.
/// </summary>
public static class EffectivenessGridModel
{
    /// <summary>
    ///     Builds the full axes × axes cell matrix. Each pair resolves most-specific-wins over the
    ///     chart's entries: an exact pair row is AUTHORED (carrying its Multiplier + Kind), an
    ///     ancestor-covered pair is INHERITED (carrying the winner's value), and an absent pair is
    ///     the 1.0 DEFAULT. An empty chart (zero entries) yields an all-default matrix.
    /// </summary>
    public static IReadOnlyList<GridCell> BuildGrid(IReadOnlyList<Category> axes, EffectivenessChart chart)
    {
        var entries = chart.Entries?.ToList() ?? new List<EffectivenessEntry>();
        var cells = new List<GridCell>(axes.Count * axes.Count);
        foreach (var attacker in axes)
        {
            foreach (var defender in axes)
            {
                cells.Add(Classify(attacker, defender, entries));
            }
        }
        return cells;
    }

    /// <summary>
    ///     Whether materializing this cell as an explicit chart row is a SEMANTIC change. Only an
    ///     INHERITED cell adds a distinct multiplicative factor when authored (a multi-category
    ///     participant gains an explicit row even at the same displayed value); authoring an
    ///     already-authored or default cell is not a semantic change.
    /// </summary>
    public static bool MaterializingIsSemanticChange(GridCell cell) =>
        cell.Provenance == GridCellProvenance.InheritedFromAncestor;

    private static GridCell Classify(Category attacker, Category defender, IReadOnlyList<EffectivenessEntry> entries)
    {
        var winner = EffectivenessAlgorithm.SelectWinner(entries, attacker, defender,
            onAmbiguousTie: (priorWinner, challenger) => JmoLogger.Warning("EffectivenessGridModel",
                $"[Effectiveness] Ambiguous chart config: rows '{priorWinner.ResourceName}' and '{challenger.ResourceName}' share equal specificity and priority for " +
                $"({attacker.CategoryName}, {defender.CategoryName}); the grid renders the name-order winner."));

        if (winner == null)
        {
            return new GridCell(attacker, defender, 1.0f, EffectivenessCellKind.Scaling, GridCellProvenance.Default);
        }

        bool exact = winner.Attacker.CategoryName == attacker.CategoryName
            && winner.Defender.CategoryName == defender.CategoryName;
        GridCellProvenance provenance = exact ? GridCellProvenance.Authored : GridCellProvenance.InheritedFromAncestor;
        return new GridCell(attacker, defender, winner.Multiplier, winner.Kind, provenance, winner);
    }
}
