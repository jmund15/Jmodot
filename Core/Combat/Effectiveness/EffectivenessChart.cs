namespace Jmodot.Core.Combat.Effectiveness;

using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Shared.GodotExceptions;

/// <summary>
/// Designer-authored set of directional <see cref="EffectivenessEntry" /> rows. Consumed by
/// <see cref="EffectivenessResolver" />, which snapshots the rows once and resolves
/// most-specific-wins over the Category hierarchy. Unauthored pairs resolve to 1.0 (the chart is
/// a total function over the pair space).
/// </summary>
[GlobalClass, Tool]
public partial class EffectivenessChart : Resource
{
    /// <summary>The chart's rows. Each (Attacker, Defender) name pair appears once; a null row, a
    /// negative or non-finite Multiplier, or an Immunity row with a non-neutral Multiplier fails
    /// <see cref="Validate"/>.</summary>
    [Export] public Array<EffectivenessEntry> Entries { get; private set; } = new();

    /// <summary>
    /// Rejects a missing row list, a null row, a duplicate <c>(Attacker, Defender)</c> pair, a negative or
    /// non-finite <c>Multiplier</c>, an <c>Immunity</c> row with a non-<c>1.0</c> <c>Multiplier</c>, and a
    /// missing required export. <see cref="EffectivenessResolver"/> calls it at construction; call it earlier
    /// to refuse a broken chart before anything else is set up.
    /// </summary>
    /// <exception cref="ResourceConfigurationException">The chart breaks one of those rules.</exception>
    public void Validate()
    {
        if (Entries == null)
        {
            const string noListMsg = "EffectivenessChart.Entries is missing; a chart with no rows holds an empty array.";
            JmoLogger.Error(this, noListMsg);
            throw new ResourceConfigurationException(noListMsg, this);
        }

        var seenPairs = new HashSet<(string, string)>();
        foreach (var entry in Entries)
        {
            if (entry == null)
            {
                var nullMsg = "EffectivenessChart.Entries contains a null row; every authored row must reference an EffectivenessEntry.";
                JmoLogger.Error(this, nullMsg);
                throw new ResourceConfigurationException(nullMsg, this);
            }
            entry.ValidateRequiredExports();

            if (!EffectivenessEntry.IsValueLegal(entry.Multiplier, entry.Kind, out string illegalReason))
            {
                var msg = $"EffectivenessEntry '{entry.ResourceName}' {illegalReason}: {entry.Multiplier}.";
                JmoLogger.Error(this, msg);
                throw new ResourceConfigurationException(msg, entry);
            }

            var pair = (entry.Attacker.CategoryName, entry.Defender.CategoryName);
            if (!seenPairs.Add(pair))
            {
                var msg = $"EffectivenessChart has a duplicate (Attacker, Defender) pair ({pair.Item1}, {pair.Item2}).";
                JmoLogger.Error(this, msg);
                throw new ResourceConfigurationException(msg, this);
            }
        }
    }

    #region Test Helpers
#if TOOLS
    internal void SetEntries(Array<EffectivenessEntry> value) => Entries = value;
#endif
    #endregion
}
