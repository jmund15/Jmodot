namespace Jmodot.Core.PointCloud.Shapes;

using System;
using Godot;

/// <summary>
/// An axis-aligned box. Scale holds the half-extents; flattened it is a rectangle.
/// </summary>
[GlobalClass, Tool]
public partial class BoxCloudShape : PointCloudShapeStrategy
{
    public override Vector3 GetHalfExtents(Vector3 scale) => scale;

    public override bool IsInside(Vector3 point, Vector3 scale)
    {
        return Math.Abs(point.X) <= scale.X &&
               Math.Abs(point.Y) <= scale.Y &&
               Math.Abs(point.Z) <= scale.Z;
    }

    public override float ComputeVolume(Vector3 scale)
    {
        return 8f * scale.X * scale.Y * scale.Z;
    }

    public override float ComputeArea(Vector3 scale)
    {
        return 4f * scale.X * scale.Y;
    }
}
