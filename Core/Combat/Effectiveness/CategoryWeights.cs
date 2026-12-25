namespace Jmodot.Core.Combat.Effectiveness;

using System;
using System.Collections.Generic;

/// <summary>
///     How strongly an entity carries each category, by name: an authored category counts in full (1.0), an
///     acquired one as its strength over the saturation strength, clamped to 0..1. A name that is both takes
///     the higher.
/// </summary>
public static class CategoryWeights
{
    /// <summary>Clamps an acquired strength to a weight in [0, 1]. A non-positive <paramref name="saturationStrength"/>
    /// is a NaN denominator — the guard resolves to intrinsic <c>1.0</c>.</summary>
    public static float FromStrength(float strength, float saturationStrength)
        => saturationStrength <= 0f ? 1f : Math.Clamp(strength / saturationStrength, 0f, 1f);

    /// <summary>Per-name weight map: authored names are intrinsic <c>1.0</c>, each contribution is clamped via
    /// <see cref="FromStrength"/>, and a name present in both takes the max. A non-positive
    /// <paramref name="saturationStrength"/> is for the caller to reject where it is authored: this resolves such
    /// a call to all-intrinsic weights and says nothing.</summary>
    public static Dictionary<string, float> ResolveWeights(
        IReadOnlyList<string>? authoredCategoryNames,
        IReadOnlyList<KeyValuePair<string, float>> contributions,
        float saturationStrength)
    {
        var result = new Dictionary<string, float>();
        if (authoredCategoryNames != null)
        {
            foreach (var name in authoredCategoryNames)
            {
                if (name != null) { result[name] = 1f; }
            }
        }
        foreach (var (name, strength) in contributions)
        {
            if (name == null) { continue; }
            float weight = FromStrength(strength, saturationStrength);
            result[name] = result.TryGetValue(name, out var existing) ? Math.Max(existing, weight) : weight;
        }
        return result;
    }
}
