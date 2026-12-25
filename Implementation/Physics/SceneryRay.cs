namespace Jmodot.Implementation.Physics;

using Godot;
using GCol = Godot.Collections;

/// <summary>
/// Rays that ask about walls and floors. A creature (a <see cref="CharacterBody3D"/>) is neither, whatever physics
/// layer it is on: it hides nothing and holds nothing up.
/// </summary>
public static class SceneryRay
{
    public static bool IsCreature(GodotObject? collider) => collider is CharacterBody3D;

    /// <summary>
    /// The first hit along <paramref name="query"/> that is no creature, empty when there is none. Every creature passed
    /// is added to the query's exclusions.
    /// </summary>
    /// <param name="space">The space the ray runs in.</param>
    /// <param name="query">The ray to cast.</param>
    /// <param name="exclusions">The array the query's exclusions were set from, to add to it instead of to a copy.</param>
    public static GCol.Dictionary Cast(
        PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D query, GCol.Array<Rid>? exclusions = null)
    {
        var hit = space.IntersectRay(query);
        while (hit.Count > 0 && IsCreature(hit["collider"].AsGodotObject()))
        {
            exclusions ??= query.Exclude;
            exclusions.Add(hit["rid"].AsRid());
            query.Exclude = exclusions;
            hit.Dispose();
            hit = space.IntersectRay(query);
        }

        return hit;
    }
}
