namespace Jmodot.Implementation.Shared;

using Godot;
using Jmodot.Core.Physics;

/// <summary>
/// The one home for how a resolved placement lands on a spawned root: position from the placement
/// (lifted by the root's <see cref="IGroundable.GroundOffset"/> when it is groundable, so the placement
/// names where the root TOUCHES the ground, not where its origin sits), orientation world-aligned, scale
/// as the root's own scene authored it. <see cref="PlaceAndAdd"/> is the entry that also parents the root,
/// so the pose is written first by construction.
/// <para>
/// Two independent paths carry a room's authoring frame onto a spawned root, and both must be cleared
/// here. A placement is resolved from a marker's <c>GlobalTransform</c>, and markers sit under
/// rooms the floor builder yaws by quadrant, so the placement's BASIS is the room's. Parentage carries
/// the same yaw again — a spawned root is added under an encounter root inside that same rotated room —
/// so clearing only the placement basis would still leave the root yawed.
/// </para>
/// <para>
/// Why a yaw is not harmless: entity sprite subtrees bake the iso tilt as a rotation about their own
/// local X. Composing a root yaw with that tilt rotates the tilt AXIS, so the sprite reads as a sideways
/// lean instead of a camera-facing plane — no error, no failing gate, visible only at playtest. Rooms own
/// where an entity stands; the entity owns which way it faces.
/// </para>
/// </summary>
public static class SpawnRootPlacement
{
    /// <summary>
    /// Places <paramref name="root"/> at <paramref name="placement"/> and parents it under
    /// <paramref name="parent"/>, in that order: a physics body is created in the physics space at the
    /// pose it has when it enters the tree, so a pose written after parenting leaves the server on the
    /// old one until the next step (see <see cref="PlaceRoot"/>). The pose follows
    /// <see cref="PlaceRoot"/>'s contract, including the <see cref="IGroundable.GroundOffset"/> lift, so
    /// <paramref name="placement"/> names ground contact for a groundable root.
    /// </summary>
    /// <param name="label">
    /// When non-empty, <paramref name="root"/> is named through <see cref="SpawnNaming.Attach"/> before it
    /// enters the tree (a later rename leaves the engine's <c>@</c>-prefixed name in every reference
    /// already resolved). Empty keeps the root's own name.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="parent"/> is null.</exception>
    public static void PlaceAndAdd(Node3D root, Node parent, Transform3D placement, string label = "")
    {
        System.ArgumentNullException.ThrowIfNull(parent);

        PlaceRoot(root, parent, placement);
        SpawnNaming.Attach(parent, root, label);
    }

    /// <summary>
    /// Moves <paramref name="root"/> to <paramref name="placement"/>'s origin, clears every rotation
    /// reaching it from the placement or from <paramref name="parent"/>'s chain, and preserves the
    /// root's authored scale. When <paramref name="root"/> is <see cref="IGroundable"/> the origin is
    /// raised by its <see cref="IGroundable.GroundOffset"/>, so <paramref name="placement"/> names where
    /// the root touches the ground and the body origin lands that far above it; a caller passing a body
    /// origin it has already lifted would lift twice. Call BEFORE parenting under <paramref name="parent"/>: the pose is
    /// written as the root's local transform, so it holds with or without a tree, and a physics body
    /// under the root is CREATED at this pose when it enters the tree. A body added at the origin and
    /// moved afterwards inside a physics tick keeps the origin as its physics pose until the step
    /// runs (Jolt applies a kinematic transform write at the next step, and
    /// <c>force_update_transform</c> does not change that), so every body moving that tick collides
    /// with a ghost at the origin.
    /// </summary>
    public static void PlaceRoot(Node3D root, Node parent, Transform3D placement)
    {
        Vector3 origin = placement.Origin;
        if (root is IGroundable groundable)
        {
            origin += Vector3.Up * groundable.GroundOffset;
        }

        Transform3D world = new(Basis.Identity.Scaled(root.Scale), origin);
        root.Transform = SpatialFrameOf(parent).AffineInverse() * world;
    }

    /// <summary>
    /// The world frame a child of <paramref name="parent"/> resolves against. The engine chains a
    /// Node3D only through a DIRECT Node3D parent (Node3D.data.parent is set from get_parent() alone);
    /// under a plain Node its local transform is its world transform, whatever spatial ancestors sit
    /// above. Walking further up would place the root off by that ancestor's frame.
    /// </summary>
    private static Transform3D SpatialFrameOf(Node parent)
        => parent is Node3D spatial ? spatial.GlobalTransform : Transform3D.Identity;

    /// <summary>
    /// The world-aligned form of <paramref name="placement"/> — same origin, no rotation, unit scale.
    /// For callers that hand a transform to a spawn API instead of applying it to a node themselves;
    /// prefer <see cref="PlaceRoot"/> whenever the node is in hand, since only that overload can also
    /// clear rotation inherited through the parent chain.
    /// </summary>
    public static Transform3D WorldAligned(Transform3D placement)
        => new(Basis.Identity, placement.Origin);
}
