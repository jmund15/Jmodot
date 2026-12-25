namespace Jmodot.Core.PointCloud.Shapes;

using System;
using Godot;

/// <summary>
/// A vertical cylinder. Scale.X is the radius and Scale.Y the half-height; flattened it is a circle of that
/// radius on the XY plane (upright, not on the ground).
/// </summary>
[GlobalClass, Tool]
public partial class CylinderCloudShape : PointCloudShapeStrategy
{
    public override Vector3 GetHalfExtents(Vector3 scale) => new(scale.X, scale.Y, scale.X);

    public override bool IsInside(Vector3 point, Vector3 scale)
    {
        float horizontalDistSq = point.X * point.X + point.Z * point.Z;
        return horizontalDistSq <= scale.X * scale.X && Math.Abs(point.Y) <= scale.Y;
    }

    public override Vector3 GetPlaneHalfExtents(Vector3 scale) => new(scale.X, scale.X, 0f);

    public override bool IsInsidePlane(Vector3 point, Vector3 scale)
    {
        return point.X * point.X + point.Y * point.Y <= scale.X * scale.X;
    }

    public override float ComputeVolume(Vector3 scale)
    {
        float r = scale.X;
        float h = scale.Y * 2f;
        return Mathf.Pi * r * r * h;
    }

    public override float ComputeArea(Vector3 scale)
    {
        float r = scale.X;
        return Mathf.Pi * r * r;
    }
}
