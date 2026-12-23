namespace Jmodot.Core.Shared;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Group spawn primitive: instantiate copies of a <see cref="PackedScene"/> at given
/// transforms under a host node, tracked by a group tag so a whole group can be despawned together. Despawn
/// is <c>IsInstanceValid</c>-guarded (a spawned node may have been freed independently by another owner).
/// </summary>
public interface IGroupSpawner
{
    /// <summary>
    /// Instantiates one copy of <paramref name="scene"/> per entry in <paramref name="placements"/>, parents
    /// each under the host, sets its global transform to that placement, tracks them under
    /// <paramref name="groupTag"/>, and returns the spawned nodes. A second call with the same tag adds to
    /// that group.
    /// </summary>
    /// <param name="configureBeforeParent">
    /// Optional per-node hook invoked once per instantiated node STRICTLY BEFORE it is parented — the only
    /// window in which a caller can write onto the node before <c>AddChild</c> fires its <c>_Ready</c>
    /// (bootstrap + component Initialize). The caller supplies any game context by closure; the spawner
    /// stays free of game concepts.
    /// </param>
    IReadOnlyList<Node3D> TrySpawnGroup(StringName groupTag, PackedScene scene, IReadOnlyList<Transform3D> placements,
        Action<Node3D>? configureBeforeParent = null);

    /// <summary>Frees every tracked node under <paramref name="groupTag"/> (<c>IsInstanceValid</c>-guarded)
    /// and forgets the group. No-op for an unknown tag.</summary>
    void DespawnGroup(StringName groupTag);
}
