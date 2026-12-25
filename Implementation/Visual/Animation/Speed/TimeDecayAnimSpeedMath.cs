namespace Jmodot.Implementation.Visual.Animation.Speed;

using System;

/// <summary>
/// Pure static math for time-based animation speed decay.
/// No Godot dependencies — testable without runtime.
/// </summary>
public static class TimeDecayAnimSpeedMath
{
    /// <summary>
    /// Normalizes elapsed time into [0, 1] range based on duration.
    /// Returns 1.0 if duration is zero or negative (instant completion).
    /// </summary>
    public static float NormalizeTime(float elapsedTime, float duration)
    {
        if (duration <= 0f) { return 1f; }
        return Math.Clamp(elapsedTime / duration, 0f, 1f);
    }

    /// <summary>
    /// Computes the interpolated scale between initial and target, clamped to minimum.
    /// Linear interpolation: scale = initial + (target - initial) * t.
    /// </summary>
    public static float ComputeScale(
        float normalizedTime, float initialScale, float targetScale, float minimumScale)
    {
        float t = Math.Clamp(normalizedTime, 0f, 1f);
        float scale = initialScale + (targetScale - initialScale) * t;
        return MathF.Max(scale, minimumScale);
    }
}
