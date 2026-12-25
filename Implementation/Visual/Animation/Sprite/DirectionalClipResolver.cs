namespace Jmodot.Implementation.Visual.Animation.Sprite;

using System;
using System.Collections.Generic;
using Core.Visual.Animation.Sprite;
using Godot;

/// <summary>
/// Pure resolution of which concrete clip an animator should play for a directional request,
/// degrading through up to three tiers per the caller's <see cref="SlotFallbackPolicy"/>.
/// </summary>
public static class DirectionalClipResolver
{
    /// <summary>
    /// Resolves the clip name to play, or null when nothing resolves.
    /// Tier 1 (both policies): the exact "{baseName}{separator}{directionLabel}".
    /// Tier 2 (<see cref="SlotFallbackPolicy.NearestDirectional"/> only): the nearest existing
    /// directional variant with a POSITIVE dot product against <paramref name="currentDirection"/>;
    /// skipped when the direction is zero-approx or no labels are supplied. Equidistant ties resolve to
    /// insertion order (strict greater-than).
    /// Tier 3 (both policies): the undirected <paramref name="baseName"/> — a perpendicular or opposed
    /// variant is never nearer than the side-view base the facing mirror already handles.
    /// Tier 4 (NearestDirectional only): any existing variant by max dot, so a request with no base
    /// and only off-axis art still shows something rather than nothing.
    /// </summary>
    public static StringName? Resolve(
        Func<StringName, bool> hasAnimation,
        StringName baseName,
        string directionLabel,
        Vector3 currentDirection,
        IReadOnlyDictionary<Vector3, string> directionLabels,
        string separator,
        SlotFallbackPolicy policy)
    {
        var finalName = BuildFinalName(baseName, directionLabel, separator);
        if (hasAnimation(finalName))
        {
            return finalName;
        }

        if (policy == SlotFallbackPolicy.NearestDirectional)
        {
            var nearest = FindClosestAvailableDirectional(hasAnimation, baseName, currentDirection, directionLabels, separator, requirePositiveDot: true);
            if (nearest != null)
            {
                return nearest;
            }
        }

        if (hasAnimation(baseName))
        {
            return baseName;
        }

        if (policy == SlotFallbackPolicy.NearestDirectional)
        {
            return FindClosestAvailableDirectional(hasAnimation, baseName, currentDirection, directionLabels, separator, requirePositiveDot: false);
        }

        return null;
    }

    /// <summary>
    /// The clip <paramref name="request"/> plays, or null when nothing resolves: its base name through every
    /// tier first, and only when that finds nothing, its name without what the art varies.
    /// </summary>
    public static StringName? Resolve(
        Func<StringName, bool> hasAnimation,
        in DirectionalAnimRequest request,
        SlotFallbackPolicy policy)
    {
        var varied = Resolve(
            hasAnimation, request.BaseName, request.DirectionLabel, request.Direction,
            request.DirectionLabels, request.Separator, policy);
        if (varied != null || request.UnvariedName == request.BaseName)
        {
            return varied;
        }

        return Resolve(
            hasAnimation, request.UnvariedName, request.DirectionLabel, request.Direction,
            request.DirectionLabels, request.Separator, policy);
    }

    /// <summary>
    /// Combines an undirected base name with a non-empty directional label.
    /// </summary>
    public static StringName BuildFinalName(StringName baseName, string directionLabel, string separator)
    {
        if (string.IsNullOrEmpty(directionLabel))
        {
            return baseName;
        }
        return new StringName($"{baseName}{separator}{directionLabel}");
    }

    /// <summary>
    /// <paramref name="name"/> without its last <paramref name="separator"/>-led part: "hurt_1_down" gives "hurt_1".
    /// Returns it unchanged when it has no such part.
    /// </summary>
    public static string CutLastPart(string name, string separator)
    {
        if (string.IsNullOrEmpty(separator))
        {
            return name;
        }

        var at = name.LastIndexOf(separator, StringComparison.Ordinal);
        return at > 0 ? name[..at] : name;
    }

    /// <summary>
    /// The undirected base name behind a resolved clip name — the inverse of
    /// <see cref="BuildFinalName"/>. A consumer that keys on the LOGICAL animation a request named
    /// (an anim-mapped sound profile) reads this, so mounting a direction set does not silently
    /// orphan every authored key.
    /// Returns <paramref name="finalName"/> unchanged when it carries no separator-plus-known-label
    /// suffix. Pure: it derives from the name alone, so it stays correct for a clip that has already
    /// been superseded — unlike the orchestrator's <c>BaseAnimName</c>, which has moved on by then.
    /// </summary>
    public static StringName StripDirectionLabel(
        StringName finalName,
        IReadOnlyDictionary<Vector3, string> directionLabels,
        string separator)
    {
        if (directionLabels == null || string.IsNullOrEmpty(separator))
        {
            return finalName;
        }

        var name = finalName.ToString();
        foreach (var label in directionLabels.Values)
        {
            if (string.IsNullOrEmpty(label))
            {
                continue;
            }

            var suffix = separator + label;
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal))
            {
                return new StringName(name[..^suffix.Length]);
            }
        }

        return finalName;
    }

    private static StringName? FindClosestAvailableDirectional(
        Func<StringName, bool> hasAnimation,
        StringName baseName,
        Vector3 currentDirection,
        IReadOnlyDictionary<Vector3, string> directionLabels,
        string separator,
        bool requirePositiveDot)
    {
        if (currentDirection.IsZeroApprox() || directionLabels == null)
        {
            return null;
        }

        StringName? best = null;
        var bestDot = float.MinValue;
        foreach (var kvp in directionLabels)
        {
            var candidate = BuildFinalName(baseName, kvp.Value, separator);
            if (!hasAnimation(candidate))
            {
                continue;
            }

            var dot = kvp.Key.Dot(currentDirection);
            if (requirePositiveDot && !(dot > 0f))
            {
                continue;
            }

            if (dot > bestDot)
            {
                bestDot = dot;
                best = candidate;
            }
        }

        return best;
    }
}
