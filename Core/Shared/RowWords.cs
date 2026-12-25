namespace Jmodot.Core.Shared;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>The wording every <see cref="IRowText"/> shares, so numbers, bands and empty slots read alike.</summary>
public static class RowWords
{
    private static readonly string[] KindSuffixes = { "BTCondition", "Condition" };

    /// <summary>The words of a check with nothing to tell apart: its type name, spaced, without the kind it ends in.</summary>
    public static string OfType(Type type)
    {
        var name = type.Name;
        var kind = KindSuffixes.FirstOrDefault(suffix => name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal));
        if (kind != null) { name = name[..^kind.Length]; }

        var spaced = name.Capitalize();
        return spaced.Length < 2 ? spaced : spaced[0] + spaced[1..].ToLowerInvariant();
    }

    public static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Percent(float fraction) => $"{Number(fraction * 100f)}%";

    /// <summary>What a slot holds, or "nothing" when it is empty.</summary>
    public static string Slot(Resource? resource) => resource == null ? "nothing" : resource.RowLabel();

    /// <summary>A typed name, or "nothing" when it is empty.</summary>
    public static string Key(StringName? key) => key == null || key.IsEmpty ? "nothing" : key.ToString();

    /// <summary>The filled slots joined by <paramref name="joiner"/>, or <paramref name="whenEmpty"/>.</summary>
    public static string List(IEnumerable<Resource?>? resources, string joiner, string whenEmpty)
    {
        var labels = (resources ?? Array.Empty<Resource>()).Where(r => r != null).Select(r => r!.RowLabel()).ToArray();
        return labels.Length == 0 ? whenEmpty : string.Join($" {joiner} ", labels);
    }

    /// <summary>
    /// "2 to 5 m", "at least 2 m", "at most 5 m", or null when neither bound limits anything. An upper bound
    /// at or past <paramref name="open"/> counts as none.
    /// </summary>
    public static string? Band(float min, float max, float floor = 0f, float open = float.MaxValue, string unit = "")
    {
        var hasMin = min > floor;
        var hasMax = max < open;
        if (!hasMin && !hasMax) { return null; }
        if (!hasMin) { return $"at most {Number(max)}{unit}"; }
        return hasMax ? $"{Number(min)} to {Number(max)}{unit}" : $"at least {Number(min)}{unit}";
    }
}
