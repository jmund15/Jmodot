namespace Jmodot.Implementation.Visual.Animation.Sprite;

using System.Collections.Generic;
using Core.Visual.Animation.Sprite;
using Godot;

/// <summary>
/// Pure composition of an animation's BASE name from a state's plain stem plus whatever variation
/// the entity's art contributes — "hurt" becomes "hurt_1". Runs upstream of
/// <see cref="DirectionalClipResolver"/>, which then applies its unchanged three-tier ladder to the
/// varied stem, so direction remains entirely the resolver's concern.
/// </summary>
/// <remarks>
/// Static and pure for the same reason the resolver is: it is the one piece of the orchestrator's
/// name assembly that a Logic suite must be able to pin without standing up a Node and an animator.
/// </remarks>
public static class AnimationBaseNameComposer
{
    /// <summary>
    /// Returns <paramref name="baseName"/> verbatim when no source contributes anything — the
    /// equivalence every state that authors no variation depends on. Otherwise applies each
    /// source's contribution in ascending <see cref="AnimVariantSource.Order"/> through
    /// <paramref name="convention"/>, defaulting to a "_"-separated suffix.
    /// </summary>
    public static StringName Compose(
        StringName baseName,
        IReadOnlyList<AnimVariantSource>? sources,
        AnimationNamingConvention? convention)
    {
        if (sources == null || sources.Count == 0)
        {
            return baseName;
        }

        List<string>? variants = null;
        foreach (var source in Ordered(sources))
        {
            var variant = source.SelectAnimVariant(baseName);
            if (string.IsNullOrEmpty(variant))
            {
                continue;
            }

            variants ??= new List<string>(sources.Count);
            variants.Add(variant);
        }

        if (variants == null)
        {
            return baseName;
        }

        // Allocated on first varied composition, never at static init: a Resource constructed
        // before the engine is up would fault a pure-CLR host.
        convention ??= _defaultConvention ??= new SuffixNamingConvention();
        return convention.GetFullAnimationName(baseName, variants);
    }

    /// <summary>
    /// Every name <see cref="Compose"/> could give <paramref name="baseName"/>, the bare name first, from what each
    /// source says it may contribute. A source that cannot list its labels adds none.
    /// </summary>
    public static IEnumerable<StringName> PossibleNames(
        StringName baseName,
        IReadOnlyList<AnimVariantSource>? sources,
        AnimationNamingConvention convention)
    {
        var rows = new List<List<string>> { new() };
        foreach (var source in Ordered(sources ?? System.Array.Empty<AnimVariantSource>()))
        {
            var labels = source.PossibleVariants(baseName);
            var extended = new List<List<string>>(rows);
            foreach (var row in rows)
            {
                foreach (var label in labels)
                {
                    extended.Add(new List<string>(row) { label });
                }
            }
            rows = extended;
        }

        foreach (var row in rows)
        {
            yield return row.Count == 0 ? baseName : convention.GetFullAnimationName(baseName, row);
        }
    }

    /// <summary>
    /// The shortest base name that <paramref name="sources"/> can vary into <paramref name="variedName"/>, or null when
    /// none can. The inverse of <see cref="Compose"/> for a name no one has composed yet.
    /// </summary>
    public static StringName? FindBaseName(
        StringName variedName,
        IReadOnlyList<AnimVariantSource>? sources,
        AnimationNamingConvention convention)
    {
        if (sources == null || sources.Count == 0)
        {
            return null;
        }

        var name = variedName.ToString();
        for (var length = 1; length < name.Length; length++)
        {
            var candidate = new StringName(name[..length]);
            foreach (var possible in PossibleNames(candidate, sources, convention))
            {
                if (possible == variedName)
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    // Insertion-stable ascending sort over a list that is authored per entity and never large:
    // List.Sort is unstable, so two sources sharing an Order would swap between frames.
    private static IEnumerable<AnimVariantSource> Ordered(IReadOnlyList<AnimVariantSource> sources)
    {
        var ordered = new List<AnimVariantSource>(sources.Count);
        foreach (var source in sources)
        {
            if (source == null)
            {
                continue;
            }

            var insertAt = ordered.Count;
            while (insertAt > 0 && ordered[insertAt - 1].Order > source.Order)
            {
                insertAt--;
            }
            ordered.Insert(insertAt, source);
        }
        return ordered;
    }

    private static SuffixNamingConvention? _defaultConvention;
}
