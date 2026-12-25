namespace Jmodot.Implementation.Movement.TurnRate;

using Godot;

/// <summary>Turns a heading toward another no faster than a given rate, in 2D and 3D.</summary>
public static class TurnLimit
{
    /// <summary>
    /// Limits the rotation from previous to desired direction by a maximum angular speed.
    /// Operates on the XZ plane — Y components are flattened to zero. A turned result keeps
    /// <paramref name="desired"/>'s length, so a partial input stays partial.
    /// Returns the desired direction directly when: rate is 0 (unlimited), previous is zero
    /// (first frame), desired is zero (idle), or the angle is within the allowed rotation.
    /// </summary>
    public static Vector3 Apply(
        Vector3 previous, Vector3 desired, float maxTurnRateDegrees, float delta)
    {
        // No smoothing
        if (maxTurnRateDegrees <= 0f || delta <= 0f)
        {
            return desired;
        }

        // Idle → return zero
        if (desired.IsZeroApprox())
        {
            return Vector3.Zero;
        }

        // First frame / coming from idle → snap to desired
        if (previous.IsZeroApprox())
        {
            return desired;
        }

        // Flatten to XZ plane for ground-based rotation
        Vector3 flatPrev = new Vector3(previous.X, 0, previous.Z);
        Vector3 flatDesired = new Vector3(desired.X, 0, desired.Z);

        if (flatPrev.LengthSquared() < 0.001f || flatDesired.LengthSquared() < 0.001f)
        {
            return desired;
        }

        flatPrev = flatPrev.Normalized();
        flatDesired = flatDesired.Normalized();
        float strength = desired.Length();

        float angleRad = flatPrev.AngleTo(flatDesired);

        // Already aligned
        if (angleRad < 0.001f)
        {
            return flatDesired * strength;
        }

        float maxRadians = Mathf.DegToRad(maxTurnRateDegrees) * delta;

        // Can reach desired this frame
        if (angleRad <= maxRadians)
        {
            return flatDesired * strength;
        }

        // Near-antiparallel: Slerp is degenerate when vectors are ~180° apart.
        // Manually rotate around the Y axis by the clamped angle.
        if (angleRad > Mathf.Pi - 0.01f)
        {
            // Choose perpendicular direction on XZ plane (rotate 90° around Y)
            Vector3 perp = new Vector3(-flatPrev.Z, 0, flatPrev.X).Normalized();
            // Use cross product to pick the side closer to desired
            float cross = flatPrev.X * flatDesired.Z - flatPrev.Z * flatDesired.X;
            if (cross < 0) { perp = -perp; }
            // Rotate from previous toward perp by maxRadians
            float t = maxRadians / (Mathf.Pi / 2f); // fraction of 90° toward perp
            if (t >= 1f) { return perp * strength; }
            return flatPrev.Slerp(perp, t).Normalized() * strength;
        }

        // Slerp by the clamped fraction
        float sT = maxRadians / angleRad;
        Vector3 result = flatPrev.Slerp(flatDesired, sT);

        return result.Normalized() * strength;
    }

    /// <summary>
    /// Limits the rotation from previous to desired direction by a maximum angular speed.
    /// Returns the desired direction directly when: rate is 0 (unlimited), previous is zero
    /// (first frame), desired is zero (idle), or the angle is within the allowed rotation.
    /// A turned result keeps <paramref name="desired"/>'s length, so a partial input stays partial.
    /// Unlike the 3D form there is no plane to flatten onto: a <see cref="Vector2"/> is already in it.
    /// </summary>
    public static Vector2 Apply(
        Vector2 previous, Vector2 desired, float maxTurnRateDegrees, float delta)
    {
        // No smoothing
        if (maxTurnRateDegrees <= 0f || delta <= 0f)
        {
            return desired;
        }

        // Idle → return zero
        if (desired.IsZeroApprox())
        {
            return Vector2.Zero;
        }

        // First frame / coming from idle → snap to desired
        if (previous.IsZeroApprox())
        {
            return desired;
        }

        if (previous.LengthSquared() < 0.001f || desired.LengthSquared() < 0.001f)
        {
            return desired;
        }

        var prevNorm = previous.Normalized();
        var desiredNorm = desired.Normalized();
        float strength = desired.Length();

        float angleRad = prevNorm.AngleTo(desiredNorm);

        // Already aligned (the AngleTo signed result has magnitude ~0)
        if (Mathf.Abs(angleRad) < 0.001f)
        {
            return desiredNorm * strength;
        }

        float maxRadians = Mathf.DegToRad(maxTurnRateDegrees) * delta;

        // Can reach desired this frame
        if (Mathf.Abs(angleRad) <= maxRadians)
        {
            return desiredNorm * strength;
        }

        // Rotate prevNorm toward desired by clamped angle (signed — preserves turning direction)
        float clamped = Mathf.Sign(angleRad) * maxRadians;
        return prevNorm.Rotated(clamped) * strength;
    }
}
