namespace Jmodot.Core.PointCloud;

using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Core.PointCloud.Shapes;

/// <summary>
/// Fills any <see cref="PointCloudShapeStrategy"/> with points, in every distribution, with a height cut and
/// flattened or not. Every point lies inside the shape and the cut, spread by volume (by area when flattened),
/// and the same parameters give the same points.
/// </summary>
public static class PointCloudSampler
{
    private const int MaxDrawsPerPoint = 1000;
    private const int PoissonTriesPerPoint = 50;

    /// <summary>
    /// Points inside <paramref name="shape"/> at <paramref name="scale"/>.
    /// <see cref="PointCloudDistribution.Random"/> gives the target count; the Poisson disk stops short when the
    /// spacing leaves no room, and with no spacing is a plain random cloud; the even grid comes near the count, never
    /// past it, and returns at least one point.
    /// </summary>
    public static List<Vector3> Sample(PointCloudShapeStrategy shape, Vector3 scale, PointCloudGenerationParams p)
    {
        var points = new List<Vector3>();
        if (p.TargetCount <= 0) { return points; }

        var region = new Region(shape, scale, p);
        var rng = new Random(p.Seed);
        switch (p.Distribution)
        {
            case PointCloudDistribution.Uniform:
                FillGrid(points, region, p.TargetCount, rng);
                break;
            case PointCloudDistribution.PoissonDisk when p.MinSpacing > 0f:
                FillPoissonDisk(points, region, p.TargetCount, p.MinSpacing, rng);
                break;
            default:
                FillRandom(points, region, p.TargetCount, rng);
                break;
        }
        return points;
    }

    private static void FillRandom(List<Vector3> points, in Region region, int count, Random rng)
    {
        while (points.Count < count && region.TryDraw(rng, out var point))
        {
            points.Add(region.Jitter(point, rng));
        }
    }

    private static void FillGrid(List<Vector3> points, in Region region, int count, Random rng)
    {
        var size = region.Max - region.Min;
        var step = GridStep(size, count);

        if (step > 0f)
        {
            var middle = (region.Min + region.Max) * 0.5f;
            var columns = CellsAlong(size.X, step);
            var rows = CellsAlong(size.Y, step);
            var layers = CellsAlong(size.Z, step);
            for (var x = 0; x < columns; x++)
            {
                for (var y = 0; y < rows; y++)
                {
                    for (var z = 0; z < layers; z++)
                    {
                        var offset = new Vector3(x - ((columns - 1) * 0.5f), y - ((rows - 1) * 0.5f), z - ((layers - 1) * 0.5f));
                        var point = middle + (offset * step);
                        if (region.Holds(point)) { points.Add(region.Jitter(point, rng)); }
                    }
                }
            }
        }

        // A thin cap or a shell can fall between every grid point.
        if (points.Count == 0 && region.TryDraw(rng, out var only)) { points.Add(only); }
        if (points.Count > count) { ThinEvenly(points, count); }
    }

    // The spacing that puts about `count` points in the box. A side thinner than the spacing holds one layer whatever
    // its length, so it is left out and the spacing is worked out over the others.
    private static float GridStep(Vector3 size, int count)
    {
        Span<float> sides = stackalloc float[] { size.X, size.Y, size.Z };
        sides.Sort();
        for (var thinnest = 0; thinnest < sides.Length; thinnest++)
        {
            var product = 1f;
            for (var i = thinnest; i < sides.Length; i++) { product *= sides[i]; }

            var step = Mathf.Pow(product / count, 1f / (sides.Length - thinnest));
            if (step > 0f && sides[thinnest] >= step) { return step; }
        }
        return 0f;
    }

    // Keeps `count` points, which rounding whole cells can overshoot. Whichever group is smaller, the kept or the
    // dropped, takes each of its points as far as it can from those it has, so both lie all through the shape.
    private static void ThinEvenly(List<Vector3> points, int count)
    {
        var dropping = points.Count - count < count;
        // The squared distance to the nearest picked point, and below zero for a picked one.
        var gaps = new float[points.Count];
        Array.Fill(gaps, float.MaxValue);
        var next = 0;
        for (var picks = Math.Min(count, points.Count - count); picks > 0; picks--)
        {
            var from = points[next];
            gaps[next] = -1f;
            var farthest = 0;
            for (var i = 0; i < gaps.Length; i++)
            {
                if (gaps[i] >= 0f) { gaps[i] = Math.Min(gaps[i], from.DistanceSquaredTo(points[i])); }
                if (gaps[i] > gaps[farthest]) { farthest = i; }
            }
            next = farthest;
        }

        var kept = 0;
        for (var i = 0; i < gaps.Length; i++)
        {
            if (gaps[i] < 0f != dropping) { points[kept++] = points[i]; }
        }
        points.RemoveRange(kept, points.Count - kept);
    }

    private static int CellsAlong(float extent, float step) => Math.Max(1, Mathf.RoundToInt(extent / step));

    private static void FillPoissonDisk(List<Vector3> points, in Region region, int count, float spacing, Random rng)
    {
        var taken = new SpatialHashGrid3D(spacing);
        for (var tries = count * PoissonTriesPerPoint; tries > 0 && points.Count < count; tries--)
        {
            if (!region.TryDraw(rng, out var point)) { return; }
            if (taken.HasNeighborWithinDistance(point, spacing)) { continue; }

            var moved = region.Jitter(point, rng);
            if (taken.HasNeighborWithinDistance(moved, spacing)) { moved = point; }
            taken.Insert(moved);
            points.Add(moved);
        }
    }

    /// <summary>The part of the shape points may be in: its box, cut in height, and what is inside it.</summary>
    private readonly struct Region
    {
        private readonly PointCloudShapeStrategy _shape;
        private readonly Vector3 _scale;
        private readonly float _jitter;

        public Region(PointCloudShapeStrategy shape, Vector3 scale, in PointCloudGenerationParams p)
        {
            _shape = shape;
            _scale = scale;
            _jitter = p.MinSpacing * p.PositionJitter;
            Flat = p.FlattenToPlane;

            var half = Flat ? shape.GetPlaneHalfExtents(scale) : shape.GetHalfExtents(scale);
            Min = new Vector3(-half.X, ((p.YMinNormalized * 2f) - 1f) * half.Y, -half.Z);
            Max = new Vector3(half.X, ((p.YMaxNormalized * 2f) - 1f) * half.Y, half.Z);
        }

        public bool Flat { get; }
        public Vector3 Min { get; }
        public Vector3 Max { get; }

        public bool Holds(Vector3 point)
            => point.Y >= Min.Y && point.Y <= Max.Y
               && (Flat ? _shape.IsInsidePlane(point, _scale) : _shape.IsInside(point, _scale));

        public bool TryDraw(Random rng, out Vector3 point)
        {
            for (var i = 0; i < MaxDrawsPerPoint; i++)
            {
                point = new Vector3(Between(rng, Min.X, Max.X), Between(rng, Min.Y, Max.Y), Between(rng, Min.Z, Max.Z));
                if (Holds(point)) { return true; }
            }
            point = default;
            return false;
        }

        /// <summary>A jitter that would leave the region is dropped, so no shape is too small to hold its points.</summary>
        public Vector3 Jitter(Vector3 point, Random rng)
        {
            if (!(_jitter > 0f)) { return point; }

            var moved = point + new Vector3(
                Between(rng, -_jitter, _jitter),
                Between(rng, -_jitter, _jitter),
                Flat ? 0f : Between(rng, -_jitter, _jitter));
            return Holds(moved) ? moved : point;
        }

        private static float Between(Random rng, float from, float to) => (float)((rng.NextDouble() * (to - from)) + from);
    }
}
