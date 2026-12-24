namespace Jmodot.Implementation.Interaction.Attachment;

using Godot;
using Jmodot.Implementation.Visual.Sprite;

/// <summary>
/// Seats a pose rider's art on the host's own drawn body: each pose asks for a place on the body and takes the nearest
/// pixel the host really draws. The right rule for any host the pose art was not drawn over.
/// </summary>
[GlobalClass, Tool]
public partial class DrawnBodyAnchorProfile3D : ScatteredAnchorProfile3D
{
    /// <summary>Metres a rider sits in front of the host's art, toward the camera, so the host never draws over it.</summary>
    [Export] public float InFront { get; private set; } = 0.1f;

    /// <inheritdoc />
    public override bool TrySeatPose(Node3D host, AttachPose pose, bool mirrored, out Vector3 worldPosition)
    {
        if (!DrawnBody.Of(host).TryFindPoint(pose.BodySpot, mirrored, out worldPosition, out var axes)) { return false; }

        var drawnAt = mirrored ? new Vector2(-pose.DrawnAt.X, pose.DrawnAt.Y) : pose.DrawnAt;
        worldPosition += (axes.Z * this.InFront) - (axes.X * drawnAt.X) - (axes.Y * drawnAt.Y);
        return true;
    }

    /// <inheritdoc />
    public override float SortingLeadFor(Node3D host, SpriteBase3D art) => DrawnBody.Of(host).SortingLeadFor(art);
}
