namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Core.Shared;

/// <summary>
/// Default <see cref="IGroupSpawner"/>: instantiates <see cref="PackedScene"/> copies under a host node and
/// tracks each spawned group by tag for collective, <c>IsInstanceValid</c>-guarded despawn. Holds no game
/// concepts; the caller owns the group's meaning.
/// <para>
/// Only a placement's ORIGIN is honoured: roots land world-aligned via <see cref="SpawnRootPlacement.PlaceAndAdd"/>,
/// so a placement basis resolved from a marker inside a yawed room does not orient the spawned node.
/// </para>
/// </summary>
public sealed class SceneGroupSpawner : IGroupSpawner
{
    private readonly Node _host;
    private readonly Dictionary<StringName, List<Node3D>> _groups = new();

    public SceneGroupSpawner(Node host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    public IReadOnlyList<Node3D> TrySpawnGroup(StringName groupTag, PackedScene scene, IReadOnlyList<Transform3D> placements,
        Action<Node3D>? configureBeforeParent = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(placements);
        if (!_groups.TryGetValue(groupTag, out var tracked))
        {
            tracked = new List<Node3D>();
            _groups[groupTag] = tracked;
        }

        var spawned = new List<Node3D>(placements.Count);
        foreach (var placement in placements)
        {
            var instance = scene.Instantiate();
            if (instance is not Node3D node)
            {
                JmoLogger.Error(_host, instance == null
                    ? $"Group '{groupTag}': '{scene.ResourcePath}' cannot be instantiated."
                    : $"Group '{groupTag}': the scene root '{instance.Name}' is a {instance.GetClass()}, not a Node3D, so it has no place to spawn.");
                instance?.Free();
                continue;
            }
            configureBeforeParent?.Invoke(node);
            SpawnRootPlacement.PlaceAndAdd(node, _host, placement);
            tracked.Add(node);
            spawned.Add(node);
        }
        return spawned;
    }

    public void DespawnGroup(StringName groupTag)
    {
        if (!_groups.Remove(groupTag, out var tracked))
        {
            return;
        }
        foreach (var node in tracked)
        {
            // A tracked node may already have been freed by another owner. QueueFree fires no death
            // event, so guard before touching the ref.
            if (GodotObject.IsInstanceValid(node))
            {
                node.QueueFree();
            }
        }
    }
}
