namespace Jmodot.Implementation.Shared;

using System.Collections.Generic;
using Components;
using Core.AI.BB;

/// <summary>
/// Which entity a node belongs to. An entity's root is the node that owns its blackboard, so a part finds its
/// entity from any depth, and stops there instead of reaching into the entity or the room around it.
/// </summary>
public static class EntityLookup
{
    /// <summary>
    /// Whether <paramref name="node"/> is the root of an entity: it owns a blackboard, the graph that holds its
    /// blackboards, or the <see cref="EntityCore"/> that makes one when it starts.
    /// </summary>
    public static bool IsEntityRoot(Node node)
        => node.TryGetFirstChildOfInterface<IBlackboardGraph>(out _, includeSubChildren: false)
           || node.TryGetFirstChildOfInterface<IBlackboard>(out _, includeSubChildren: false)
           || EntityCore.Of(node) != null;

    /// <summary><paramref name="self"/> and its ancestors, up to and including the root of its entity.</summary>
    public static IEnumerable<Node> EntityScopes(Node self)
    {
        for (var scope = self; scope != null; scope = scope.GetParent())
        {
            yield return scope;
            if (IsEntityRoot(scope)) { yield break; }
        }
    }

    /// <summary>The root of the entity <paramref name="self"/> belongs to, which may be itself. Null outside an entity.</summary>
    public static Node? FindRoot(Node self)
    {
        for (var scope = self; scope != null; scope = scope.GetParent())
        {
            if (IsEntityRoot(scope)) { return scope; }
        }

        return null;
    }

    /// <summary>
    /// <see cref="FindRoot"/>, or outside an entity the root of the scene <paramref name="self"/> was authored in.
    /// </summary>
    public static Node EntityOf(Node self) => FindRoot(self) ?? self.Owner ?? self;
}
