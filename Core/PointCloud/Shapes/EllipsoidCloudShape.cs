namespace Jmodot.Core.PointCloud.Shapes;

using Godot;

/// <summary>
/// An ellipsoid. Scale holds the X, Y and Z radii; flattened it is an ellipse.
/// </summary>
[GlobalClass, Tool]
public partial class EllipsoidCloudShape : PointCloudShapeStrategy
{
    public override Vector3 GetHalfExtents(Vector3 scale) => scale;

    public override bool IsInside(Vector3 point, Vector3 scale)
    {
        float nz = point.Z / scale.Z;
        return InsideEllipse(point, scale, nz * nz);
    }

    // Not the Z = 0 section of IsInside: an ellipse authored with a Z radius of 0 would divide by it.
    public override bool IsInsidePlane(Vector3 point, Vector3 scale) => InsideEllipse(point, scale, 0f);

    public override float ComputeVolume(Vector3 scale)
    {
        return (4f / 3f) * Mathf.Pi * scale.X * scale.Y * scale.Z;
    }

    public override float ComputeArea(Vector3 scale)
    {
        return Mathf.Pi * scale.X * scale.Y;
    }

    private static bool InsideEllipse(Vector3 point, Vector3 radii, float depthTerm)
    {
        float nx = point.X / radii.X;
        float ny = point.Y / radii.Y;
        return (nx * nx) + (ny * ny) + depthTerm <= 1.0f;
    }
}
