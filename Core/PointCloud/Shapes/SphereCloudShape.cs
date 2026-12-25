namespace Jmodot.Core.PointCloud.Shapes;

using Godot;

/// <summary>
/// A sphere. Scale.X is the radius; flattened it is a circle.
/// </summary>
[GlobalClass, Tool]
public partial class SphereCloudShape : PointCloudShapeStrategy
{
    public override Vector3 GetHalfExtents(Vector3 scale) => new(scale.X, scale.X, scale.X);

    public override bool IsInside(Vector3 point, Vector3 scale)
    {
        return point.LengthSquared() <= scale.X * scale.X;
    }

    public override float ComputeVolume(Vector3 scale)
    {
        float r = scale.X;
        return (4f / 3f) * Mathf.Pi * r * r * r;
    }

    public override float ComputeArea(Vector3 scale)
    {
        float r = scale.X;
        return Mathf.Pi * r * r;
    }
}
