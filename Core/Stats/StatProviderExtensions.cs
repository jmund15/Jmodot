namespace Jmodot.Core.Stats;

using System;

/// <summary>Reads that work a stat out together with a number from somewhere else.</summary>
public static class StatProviderExtensions
{
    /// <summary>
    /// A time two sides bring, such as an attack's own wind-up and its attacker's: <paramref name="seconds"/> plus the
    /// stat's base, with every modifier on the stat applied to the sum, and never below 0. So "+0.2 s" and "30% slower"
    /// both act on the whole time, also for a holder whose own number is 0. Without a holder, a stat or a usable
    /// number on it, the answer is <paramref name="seconds"/>.
    /// </summary>
    public static float SecondsOnTopOf(this IStatProvider? stats, Attribute? stat, float seconds)
    {
        if (stats != null && stat != null && !float.IsNaN(stats.GetStatValue(stat, float.NaN)))
        {
            float own = stats.GetStat<float>(stat).BaseValue;
            float whole = stats.ApplyModifiers(stat, seconds + own);
            if (float.IsFinite(whole)) { return Math.Max(0f, whole); }
        }

        return Math.Max(0f, seconds);
    }
}
