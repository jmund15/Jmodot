namespace Jmodot.Implementation.Persistence;

using System.Collections.Generic;
using Godot;
using GCol = Godot.Collections;

/// <summary>
/// Compares a resource with the copy of it that was written to a <c>.tres</c> and read back. A number counts as held
/// with its last digit changed, because Godot's text does that to some numbers. A property that keeps fewer digits
/// than the text rounds such a number back to the original, so the copy may hold either one.
/// </summary>
internal static class WrittenContent
{
    /// <summary>Names the first stored value of <paramref name="source"/> that <paramref name="copy"/> lost, or null.</summary>
    public static string? FirstLost(Resource source, Resource copy)
        => FirstLost(source, copy, source.GetType().Name, new HashSet<ulong>());

    private static string? FirstLost(Resource source, Resource copy, string at, HashSet<ulong> seen)
    {
        if (!seen.Add(source.GetInstanceId()))
        {
            return null;
        }

        foreach (var property in source.GetPropertyList())
        {
            if (((PropertyUsageFlags)property["usage"].AsInt64() & PropertyUsageFlags.Storage) == 0)
            {
                continue;
            }

            var name = property["name"].AsString();
            if (FirstLost(source.Get(name), copy.Get(name), $"{at}.{name}", seen) is { } lost)
            {
                return lost;
            }
        }

        return null;
    }

    private static string? FirstLost(Variant source, Variant copy, string at, HashSet<ulong> seen)
    {
        switch (source.VariantType)
        {
            // Nothing to lose.
            case Variant.Type.Nil:
                return null;

            case Variant.Type.Object:
                if (source.AsGodotObject() is not Resource resource)
                {
                    return null;
                }

                if (copy.VariantType != Variant.Type.Object || copy.AsGodotObject() is not Resource copied)
                {
                    return at;
                }

                // A resource with its own file is written as that file's path.
                var path = resource.ResourcePath;
                return path.Length > 0 && !path.Contains("::")
                    ? copied.ResourcePath == path ? null : at
                    : FirstLost(resource, copied, at, seen);

            case Variant.Type.Array:
                return copy.VariantType == Variant.Type.Array
                    ? FirstLost(source.AsGodotArray(), copy.AsGodotArray(), at, seen)
                    : at;

            case Variant.Type.Dictionary:
                return copy.VariantType == Variant.Type.Dictionary
                    ? FirstLost(source.AsGodotDictionary(), copy.AsGodotDictionary(), at, seen)
                    : at;

            default:
                var held = GD.VarToStr(copy);
                return held == GD.VarToStr(source) || held == GD.VarToStr(AfterText(source)) ? null : at;
        }
    }

    private static string? FirstLost(GCol.Array source, GCol.Array copy, string at, HashSet<ulong> seen)
    {
        if (source.Count != copy.Count)
        {
            return at;
        }

        for (var i = 0; i < source.Count; i++)
        {
            if (FirstLost(source[i], copy[i], $"{at}[{i}]", seen) is { } lost)
            {
                return lost;
            }
        }

        return null;
    }

    private static string? FirstLost(GCol.Dictionary source, GCol.Dictionary copy, string at, HashSet<ulong> seen)
    {
        if (source.Count != copy.Count)
        {
            return at;
        }

        foreach (var (key, value) in source)
        {
            // A resource used as a key is another instance in the copy, so only the count above speaks for it.
            if (key.VariantType == Variant.Type.Object)
            {
                continue;
            }

            if (!copy.TryGetValue(key, out var copied) && !copy.TryGetValue(AfterText(key), out copied))
            {
                return $"{at}[{key}]";
            }

            if (FirstLost(value, copied, $"{at}[{key}]", seen) is { } lost)
            {
                return lost;
            }
        }

        return null;
    }

    private static Variant AfterText(Variant value) => GD.StrToVar(GD.VarToStr(value));
}
