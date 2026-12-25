namespace Jmodot.Implementation.Visual.Sprite;

using Godot;

/// <summary>One sampled instant of a pose.</summary>
/// <param name="Scale">The scale multiplier at this instant; <see cref="Vector2.One"/> at weight zero.</param>
/// <param name="Offset">The tremble offset in sprite pixels.</param>
/// <param name="Weight">The ramp envelope, 0 to 1, that scaled every channel.</param>
/// <param name="Ended">True from the moment the ramp-out begins.</param>
/// <param name="Finished">True once the ramp-out has completed and the pose has nothing left to show.</param>
/// <param name="TiltDegrees">The tilt about the sprite facing axis, in degrees; zero at weight zero.</param>
public readonly record struct SpritePoseSample(Vector2 Scale, Vector2 Offset, float Weight, bool Ended, bool Finished, float TiltDegrees = 0f);

/// <summary>
/// Pure sampling of a pose at time <c>t</c>: one ramp envelope scales the crouch and the tremble
/// together. No node access, so the look is unit-testable without an engine.
/// </summary>
public static class SpritePoseDriver
{
    /// <param name="poseScale">The scale multiplier at full weight.</param>
    /// <param name="tremblePixels">Horizontal tremble amplitude in sprite pixels at full weight.</param>
    /// <param name="trembleHz">Tremble frequency.</param>
    /// <param name="rampIn">Seconds to reach full weight; 0 is instant.</param>
    /// <param name="rampOut">Seconds to return to rest after the pose ends; 0 is instant.</param>
    /// <param name="hold">False ends the pose itself the moment the ramp-in completes.</param>
    /// <param name="elapsed">Seconds since the pose began.</param>
    /// <param name="endedAt">Seconds since the pose began at which it was ended, or null while it is live.</param>
    /// <param name="tiltDegrees">Tilt at full weight about the facing axis.</param>
    /// <param name="tiltHz">0 holds a steady tilt; above 0 the tilt wobbles as a sine that starts toward <paramref name="tiltSign"/>.</param>
    /// <param name="tiltSign">+1 or -1: which way the tilt leans, from <see cref="SideSign"/>.</param>
    public static SpritePoseSample Sample(
        Vector2 poseScale, float tremblePixels, float trembleHz, float rampIn, float rampOut, bool hold,
        float elapsed, float? endedAt, float tiltDegrees = 0f, float tiltHz = 0f, float tiltSign = 1f)
    {
        var endTime = endedAt;
        if (!hold) { endTime = endTime.HasValue ? Mathf.Min(endTime.Value, rampIn) : rampIn; }

        var weight = RampWeight(elapsed, rampIn);
        var ended = false;
        var finished = false;
        if (endTime is { } end && elapsed >= end)
        {
            ended = true;
            var sinceEnd = elapsed - end;
            var outWeight = rampOut > 0f ? 1f - Mathf.Clamp(sinceEnd / rampOut, 0f, 1f) : 0f;
            weight = RampWeight(end, rampIn) * outWeight;
            finished = sinceEnd >= rampOut;
        }

        var scale = Vector2.One.Lerp(poseScale, weight);
        var offsetX = weight * tremblePixels * Mathf.Sin(Mathf.Tau * trembleHz * elapsed);
        var wobble = tiltHz > 0f ? Mathf.Sin(Mathf.Tau * tiltHz * elapsed) : 1f;
        var tilt = tiltSign * tiltDegrees * weight * wobble;
        return new SpritePoseSample(scale, new Vector2(offsetX, 0f), weight, ended, finished, tilt);
    }

    /// <summary>+1 when the blow travelled toward <paramref name="cameraRight"/>, -1 away from it; +1 when either is zero.</summary>
    public static float SideSign(Vector3 hitDirection, Vector3 cameraRight)
        => hitDirection.Dot(cameraRight) < 0f ? -1f : 1f;

    private static float RampWeight(float time, float rampIn)
        => rampIn > 0f ? Mathf.Clamp(time / rampIn, 0f, 1f) : 1f;
}
