namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;
using Jmodot.Core.Math;

/// <summary>
/// Pure static math used by VelocityScaleModifier for mode detection and derivation.
/// Core formula: speedScale = Pow(speed / baseline, sensitivity), clamped to [min, max].
/// </summary>
internal static class VelocityAnimSpeedMath
{
    private const float FallbackBaseline = 8f;

    /// <summary>
    /// Computes animation speed scale from current velocity.
    /// Uses power curve: Pow(speed / baseline, sensitivity), with optional CurveShape override. A
    /// <paramref name="minScale"/> above <paramref name="maxScale"/> is read the other way round.
    /// </summary>
    public static float ComputeScale(
        float speed, float baseline, float sensitivity,
        float minScale, float maxScale,
        CurveShape? overrideShape = null, float curveMaxVelocity = 16f)
    {
        if (baseline <= 0f) { return 1.0f; }

        speed = Mathf.Max(speed, 0f);

        float rawScale;

        if (overrideShape != null)
        {
            float normalizedInput = curveMaxVelocity > 0f ? Mathf.Clamp(speed / curveMaxVelocity, 0f, 1f) : 1f;
            rawScale = overrideShape.GetMultiplier(normalizedInput);
        }
        else if (sensitivity <= 0f)
        {
            rawScale = 1.0f;
        }
        else
        {
            rawScale = Mathf.Pow(speed / baseline, sensitivity);
        }

        return Mathf.Clamp(rawScale, Mathf.Min(minScale, maxScale), Mathf.Max(minScale, maxScale));
    }

    /// <summary>
    /// Inverse: what velocity produces a given speed scale?
    /// velocity = baseline * Pow(targetScale, 1 / sensitivity)
    /// Returns NaN if sensitivity is zero (undefined inverse).
    /// </summary>
    public static float ComputeVelocityForScale(
        float targetScale, float baseline, float sensitivity)
    {
        if (sensitivity <= 0f) { return float.NaN; }
        return baseline * Mathf.Pow(targetScale, 1f / sensitivity);
    }

    /// <summary>
    /// Derives the power curve sensitivity from two known velocity/scale points.
    /// sensitivity = Log(targetScale) / Log(targetVelocity / baseline)
    /// Returns 0.5f fallback if the inputs would cause division by zero.
    /// </summary>
    public static float DeriveSensitivity(
        float baseline, float targetVelocity, float targetScale)
    {
        if (baseline <= 0f || targetVelocity <= 0f || targetScale <= 0f) { return 0.5f; }

        float ratio = targetVelocity / baseline;
        if (ratio <= 0f || Mathf.IsEqualApprox(ratio, 1f)) { return 0.5f; }

        return Mathf.Log(targetScale) / Mathf.Log(ratio);
    }

    /// <summary>
    /// Derives the baseline velocity from a known velocity/scale point and sensitivity.
    /// baseline = knownVel / Pow(knownScale, 1/sensitivity)
    /// Returns knownVel as fallback if sensitivity is zero (undefined inverse).
    /// </summary>
    public static float DeriveBaseline(float knownVel, float knownScale, float sensitivity)
    {
        if (sensitivity <= 0f || knownScale <= 0f) { return knownVel; }
        return knownVel / Mathf.Pow(knownScale, 1f / sensitivity);
    }

    /// <summary>
    /// Derives sensitivity from min and max velocity/scale pairs (no baseline needed).
    /// sensitivity = Log(maxScale / minScale) / Log(maxVel / minVel)
    /// Returns 0.5f fallback if the inputs would cause division by zero.
    /// </summary>
    public static float DeriveSensitivityFromMinMax(
        float minVel, float maxVel, float minScale, float maxScale)
    {
        if (minVel <= 0f || maxVel <= 0f || minScale <= 0f || maxScale <= 0f) { return 0.5f; }

        float velRatio = maxVel / minVel;
        if (Mathf.IsEqualApprox(velRatio, 1f)) { return 0.5f; }

        float scaleRatio = maxScale / minScale;
        if (scaleRatio <= 0f) { return 0.5f; }

        return Mathf.Log(scaleRatio) / Mathf.Log(velRatio);
    }

    /// <summary>
    /// Extracts the speed magnitude from a velocity vector.
    /// When horizontalOnly is true, ignores the Y component (vertical axis).
    /// </summary>
    public static float ExtractSpeed(Vector3 velocity, bool horizontalOnly)
    {
        if (horizontalOnly)
        {
            return new Vector2(velocity.X, velocity.Z).Length();
        }
        return velocity.Length();
    }

    /// <summary>
    /// Resolves the effective baseline and sensitivity based on which velocity values are set.
    /// By how many velocity values are given:
    ///   Mode 0: No velocities → fallback baseline (8), manual sensitivity
    ///   Mode 1: 1 velocity + manual sensitivity → derives baseline if needed
    ///   Mode 2: 2 velocities → derives sensitivity from known points
    ///   Mode 3: 3 velocities → derives sensitivity from baseline + max; the min velocity is not read
    /// </summary>
    public static void ResolveEffectiveValues(
        float? baselineVal, float? maxScaleVal, float? minScaleVal,
        float sensitivity, float minSpeedScale, float maxSpeedScale,
        out float baseline, out float effectiveSensitivity)
    {
        int count = (baselineVal.HasValue ? 1 : 0)
                  + (maxScaleVal.HasValue ? 1 : 0)
                  + (minScaleVal.HasValue ? 1 : 0);

        switch (count)
        {
            case 0:
                // Mode 0: No velocities → fallback
                baseline = FallbackBaseline;
                effectiveSensitivity = sensitivity;
                return;

            case 1:
                // Mode 1: 1 velocity + manual sensitivity → derive baseline if needed
                effectiveSensitivity = sensitivity;
                if (baselineVal.HasValue)
                {
                    baseline = baselineVal.Value;
                }
                else if (maxScaleVal.HasValue)
                {
                    baseline = DeriveBaseline(maxScaleVal.Value, maxSpeedScale, sensitivity);
                }
                else // minScaleVal.HasValue
                {
                    baseline = DeriveBaseline(minScaleVal!.Value, minSpeedScale, sensitivity);
                }
                return;

            case 2:
                // Mode 2: 2 velocities → derive sensitivity
                if (baselineVal.HasValue && maxScaleVal.HasValue)
                {
                    baseline = baselineVal.Value;
                    effectiveSensitivity = DeriveSensitivity(baseline, maxScaleVal.Value, maxSpeedScale);
                }
                else if (baselineVal.HasValue && minScaleVal.HasValue)
                {
                    baseline = baselineVal.Value;
                    effectiveSensitivity = DeriveSensitivity(baseline, minScaleVal.Value, minSpeedScale);
                }
                else // minScaleVal + maxScaleVal
                {
                    effectiveSensitivity = DeriveSensitivityFromMinMax(
                        minScaleVal!.Value, maxScaleVal!.Value, minSpeedScale, maxSpeedScale);
                    baseline = DeriveBaseline(maxScaleVal.Value, maxSpeedScale, effectiveSensitivity);
                }
                return;

            default:
                // Mode 3: 3 velocities → derive from baseline+max
                baseline = baselineVal!.Value;
                effectiveSensitivity = DeriveSensitivity(baseline, maxScaleVal!.Value, maxSpeedScale);
                return;
        }
    }
}
