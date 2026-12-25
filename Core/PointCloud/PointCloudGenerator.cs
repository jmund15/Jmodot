namespace Jmodot.Core.PointCloud;

using System.Collections.Generic;
using Godot;
using Jmodot.Core.PointCloud.Shapes;
using Jmodot.Implementation.Shared;

/// <summary>
/// Point clouds from a <see cref="PointCloudConfig"/>: it resolves the shape, the count and the cut, and
/// <see cref="PointCloudSampler"/> makes the points.
/// </summary>
public static class PointCloudGenerator
{
    #region Main API

    /// <summary>
    /// Generates a list of points distributed within a volume defined by the config.
    /// Uses the shape strategy on the config (or an optional override).
    /// <para>
    /// Point count resolution priority:
    /// 1. <paramref name="targetCountOverride"/> — explicit caller override (highest priority).
    /// 2. <see cref="PointCloudConfig.ParticleDensity"/> × shape area/volume — auto-computed from config.
    ///    Uses <see cref="PointCloudShapeStrategy.ComputeArea"/> when <see cref="PointCloudConfig.FlattenToPlane"/>
    ///    is true, <see cref="PointCloudShapeStrategy.ComputeVolume"/> otherwise.
    /// </para>
    /// </summary>
    /// <param name="config">Configuration for distribution algorithm, shape, spacing, etc.</param>
    /// <param name="scale">Scale/radii of the shape (interpreted by the shape strategy).</param>
    /// <param name="seed">Random seed for deterministic generation.</param>
    /// <param name="targetCountOverride">Optional explicit point count (highest priority, bypasses density).</param>
    /// <param name="shapeOverride">Optional shape strategy override (e.g., auto-resolved from collision shape).</param>
    /// <param name="yMinOverride">Optional Y-cutoff override (e.g., auto-ground-clip).</param>
    /// <returns>List of 3D positions within the specified volume.</returns>
    public static List<Vector3> GeneratePoints(
        PointCloudConfig config,
        Vector3 scale,
        int seed,
        int? targetCountOverride = null,
        PointCloudShapeStrategy? shapeOverride = null,
        float? yMinOverride = null)
    {
        var shape = shapeOverride ?? config.ShapeStrategy;
        if (shape == null)
        {
            JmoLogger.Error(typeof(PointCloudGenerator), "No shape strategy configured on PointCloudConfig.");
            return new List<Vector3>();
        }

        int targetCount;
        if (targetCountOverride.HasValue)
        {
            targetCount = targetCountOverride.Value;
        }
        else
        {
            float metric = config.FlattenToPlane
                ? shape.ComputeArea(scale)
                : shape.ComputeVolume(scale);
            targetCount = PointCloudConfig.ResolveTargetCount(config.ParticleDensity, metric, config.MaxPointCount);
        }

        var genParams = new PointCloudGenerationParams
        {
            Distribution = config.Distribution,
            MinSpacing = config.MinSpacing,
            PositionJitter = config.PositionJitter,
            TargetCount = targetCount,
            YMinNormalized = yMinOverride ?? config.YMinNormalized,
            YMaxNormalized = 1.0f,
            FlattenToPlane = config.FlattenToPlane,
            Seed = seed
        };

        return PointCloudSampler.Sample(shape, scale, genParams);
    }

    #endregion
}
