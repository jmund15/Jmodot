namespace Jmodot.Core.Identification;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

/// <summary>
///     Most-specific-wins pair matching over the <see cref="Category"/> hierarchy: selects a winner among
///     candidate rows keyed by a (queryA, queryB) pair. Axis precedence (which key dominates) and the
///     ambiguity-warning policy are caller arguments.
/// </summary>
public static class CategoryPairMatcher
{
    /// <summary>Distance returned when the target is not reachable from the start category.</summary>
    public const int Unreachable = int.MaxValue;

    /// <summary>
    ///     Hops up <paramref name="from"/>'s ParentCategories to reach <paramref name="to"/> by
    ///     CategoryName; 0 if equal; MIN over paths under multiple inheritance; <see cref="Unreachable"/>
    ///     if not reached. The walk guard is REFERENCE-keyed (a same-named but distinct ancestor must
    ///     not sever a broadening path) — matching <see cref="Category.IsOrDescendsFrom"/>, the gate this
    ///     matcher calls. Do not conflate the two (name-keyed matching, reference-keyed guard).
    /// </summary>
    public static int AncestorDistance(Category from, Category to)
    {
        if (from.CategoryName == to.CategoryName) { return 0; }

        // Breadth-first, so the first name match IS the minimum. A depth-first walk cannot share one
        // visited set across sibling branches without a long path claiming a node the short path needs.
        var visited = new HashSet<Category>(ReferenceEqualityComparer.Instance) { from };
        var frontier = new List<Category> { from };
        int distance = 0;

        while (frontier.Count > 0)
        {
            distance++;
            var next = new List<Category>();
            foreach (var node in frontier)
            {
                foreach (var parent in node.ParentCategories)
                {
                    if (parent == null) { continue; }
                    if (parent.CategoryName == to.CategoryName) { return distance; }
                    if (!visited.Add(parent)) { continue; }
                    next.Add(parent);
                }
            }
            frontier = next;
        }
        return Unreachable;
    }

    /// <summary>
    ///     Selects the most-specific matching candidate among <paramref name="candidates"/> for the
    ///     (queryA, queryB) pair. A candidate matches when <c>queryA</c> and <c>queryB</c> both
    ///     descend from its keys. Ties break lexicographically: specificity per
    ///     <paramref name="firstAxisDominates"/> (smaller distance = more specific), then higher
    ///     <paramref name="priority"/>, then a deterministic total order on <paramref name="name"/>
    ///     (ordinal, lower wins). Returns the winning candidate, or default when none match. When a
    ///     residual tie (equal specificity AND equal priority) is broken, <paramref name="onAmbiguousTie"/>
    ///     fires once with the colliding (prior winner, challenger) pair so the caller can warn.
    /// </summary>
    public static T? SelectMostSpecific<T>(
        IReadOnlyList<T> candidates,
        Category queryA,
        Category queryB,
        bool firstAxisDominates,
        Func<T, Category> keyA,
        Func<T, Category> keyB,
        Func<T, int> priority,
        Func<T, string> name,
        Action<T, T>? onAmbiguousTie = null)
        => SelectMostSpecific(
            candidates,
            DistancesFrom(queryA),
            DistancesFrom(queryB),
            firstAxisDominates,
            keyA,
            keyB,
            priority,
            name,
            onAmbiguousTie);

    /// <summary>
    ///     The same selection over PRE-BUILT query distance maps — one hierarchy walk per query category
    ///     instead of one per (query, candidate) pair. A per-hit resolution carries up to 9 category pairs,
    ///     so the map is what keeps a hot path from re-walking the hierarchy for every candidate. The
    ///     maps are also the match test: a key absent from the map is not reachable, so the candidate is
    ///     skipped without an <see cref="Category.IsOrDescendsFrom"/> walk.
    /// </summary>
    /// <param name="distanceByAncestorNameA">Result of <see cref="DistancesFrom"/> for <c>queryA</c>.</param>
    /// <param name="distanceByAncestorNameB">Result of <see cref="DistancesFrom"/> for <c>queryB</c>.</param>
    public static T? SelectMostSpecific<T>(
        IReadOnlyList<T> candidates,
        IReadOnlyDictionary<string, int> distanceByAncestorNameA,
        IReadOnlyDictionary<string, int> distanceByAncestorNameB,
        bool firstAxisDominates,
        Func<T, Category> keyA,
        Func<T, Category> keyB,
        Func<T, int> priority,
        Func<T, string> name,
        Action<T, T>? onAmbiguousTie = null)
    {
        T? best = default;
        int bestDistA = Unreachable;
        int bestDistB = Unreachable;
        // Reported after the scan: a later, more specific or higher-priority row makes the tie decide nothing.
        (T Prior, T Challenger)? tie = null;

        foreach (var candidate in candidates)
        {
            if (!distanceByAncestorNameA.TryGetValue(NameOf(keyA(candidate)), out int distA)) { continue; }
            if (!distanceByAncestorNameB.TryGetValue(NameOf(keyB(candidate)), out int distB)) { continue; }

            if (best == null || IsMoreSpecific(distA, distB, bestDistA, bestDistB, firstAxisDominates))
            {
                best = candidate;
                bestDistA = distA;
                bestDistB = distB;
                tie = null;
                continue;
            }

            bool equalSpecificity = distA == bestDistA && distB == bestDistB;
            if (!equalSpecificity) { continue; }

            int candPriority = priority(candidate);
            int bestPriority = priority(best);
            if (candPriority > bestPriority)
            {
                best = candidate;
                bestDistA = distA;
                bestDistB = distB;
                tie = null;
            }
            else if (candPriority == bestPriority)
            {
                T priorBest = best;
                if (string.CompareOrdinal(name(candidate), name(priorBest)) < 0)
                {
                    best = candidate;
                    bestDistA = distA;
                    bestDistB = distB;
                }
                tie ??= (priorBest, candidate);
            }
        }

        if (tie is { } unresolved) { onAmbiguousTie?.Invoke(unresolved.Prior, unresolved.Challenger); }
        return best;
    }

    /// <summary>
    ///     Name-keyed minimum-hop distance from <paramref name="from"/> to itself (0) and to every
    ///     ancestor reachable through <see cref="Category.ParentCategories"/>. Answers both halves of a
    ///     candidate match: presence is <see cref="Category.IsOrDescendsFrom"/>, the value is
    ///     <see cref="AncestorDistance"/>. Name-keyed and reference-guarded exactly as those two are, so
    ///     a same-named but distinct ancestor neither matches nor severs a broadening path. Walked once per
    ///     category and remembered until <see cref="Category.HierarchyVersion"/> moves: target selection asks for
    ///     every candidate of every NPC every tick.
    /// </summary>
    public static IReadOnlyDictionary<string, int> DistancesFrom(Category from)
    {
        int version = Category.HierarchyVersion;
        if (Remembered.TryGetValue(from, out var known) && known.Version == version) { return known.Distances; }

        var walked = new RememberedWalk(version, WalkDistances(from));
        Remembered.AddOrUpdate(from, walked);
        return walked.Distances;
    }

    private sealed record RememberedWalk(int Version, IReadOnlyDictionary<string, int> Distances);

    // Keyed by reference, and weak, so a freed category takes its entry with it.
    private static readonly ConditionalWeakTable<Category, RememberedWalk> Remembered = new();

    private static Dictionary<string, int> WalkDistances(Category from)
    {
        var map = new Dictionary<string, int> { [NameOf(from)] = 0 };
        var visited = new HashSet<Category>(ReferenceEqualityComparer.Instance) { from };
        var frontier = new List<Category> { from };
        int distance = 0;

        while (frontier.Count > 0)
        {
            distance++;
            var next = new List<Category>();
            foreach (var node in frontier)
            {
                foreach (var parent in node.ParentCategories)
                {
                    if (parent == null) { continue; }
                    string name = NameOf(parent);
                    if (!map.ContainsKey(name)) { map[name] = distance; }
                    if (!visited.Add(parent)) { continue; }
                    next.Add(parent);
                }
            }
            frontier = next;
        }
        return map;
    }

    private static string NameOf(Category category) => category.CategoryName ?? string.Empty;

    private static bool IsMoreSpecific(int distA, int distB, int bestDistA, int bestDistB, bool firstAxisDominates)
    {
        if (firstAxisDominates)
        {
            if (distA != bestDistA) { return distA < bestDistA; }
            return distB < bestDistB;
        }
        else
        {
            if (distB != bestDistB) { return distB < bestDistB; }
            return distA < bestDistA;
        }
    }
}
