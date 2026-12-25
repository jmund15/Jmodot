namespace Jmodot.Core.PointCloud.Shapes;

using Godot;

/// <summary>
/// The shape of a point cloud. A shape says what box it sits in, what is inside it and how big it is;
/// <see cref="PointCloudSampler"/> makes the points. Exported as a Godot Resource for data-driven configuration.
/// </summary>
[GlobalClass, Tool]
public abstract partial class PointCloudShapeStrategy : Resource
{
    /// <summary>Half-size of the box around the shape at <paramref name="scale"/>, centred on the origin.</summary>
    public abstract Vector3 GetHalfExtents(Vector3 scale);

    /// <summary>
    /// Tests whether a point lies inside or on the surface of this shape.
    /// </summary>
    /// <param name="point">Point to test.</param>
    /// <param name="scale">Scale/radii of the shape.</param>
    public abstract bool IsInside(Vector3 point, Vector3 scale);

    /// <summary>
    /// Computes the 3D volume of this shape at the given scale.
    /// Used by density-based point count resolution when FlattenToPlane is false.
    /// </summary>
    public abstract float ComputeVolume(Vector3 scale);

    /// <summary>
    /// Computes the 2D projected area (XY footprint) of this shape at the given scale.
    /// Used by density-based point count resolution when FlattenToPlane is true.
    /// </summary>
    public abstract float ComputeArea(Vector3 scale);

    /// <summary><see cref="GetHalfExtents"/> of the shape flattened onto the XY plane.</summary>
    public virtual Vector3 GetPlaneHalfExtents(Vector3 scale)
    {
        var half = GetHalfExtents(scale);
        return new Vector3(half.X, half.Y, 0f);
    }

    /// <summary><see cref="IsInside"/> for the flattened shape; by default its cross-section at Z = 0.</summary>
    public virtual bool IsInsidePlane(Vector3 point, Vector3 scale) => IsInside(new Vector3(point.X, point.Y, 0f), scale);
}
