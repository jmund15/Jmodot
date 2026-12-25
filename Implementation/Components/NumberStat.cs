namespace Jmodot.Implementation.Components;

using StatAttribute = Core.Stats.Attribute;
using StatController = Core.Stats.StatController;

/// <summary>Reads a number stat, which a sheet holds either as a decimal or as a whole number.</summary>
internal static class NumberStat
{
    public static float Read(StatController stats, StatAttribute attribute, float fallback)
    {
        // A float read does not see a whole-number stat and hands back its default.
        var whole = stats.GetStatValue(attribute, int.MinValue);
        return whole != int.MinValue ? whole : stats.GetStatValue(attribute, fallback);
    }
}
