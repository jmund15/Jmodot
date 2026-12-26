namespace Jmodot.Implementation.Combat;

using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Health;

/// <summary>
/// How much of its damage a shot deals at the speed it and its target meet, against the speed it was thrown at.
/// </summary>
public static class ImpactSpeedScale
{
    /// <summary>The most a fast meeting multiplies damage by, so a barely thrown shot that is then flung cannot run away.</summary>
    public const float Most = 3f;

    /// <summary>
    /// <c>1 + share x (closing speed / launch speed - 1)</c>, never below 0. A <paramref name="share"/> of 0 follows
    /// nothing; at 1, half the speed is half the damage. A tick or chain of a hit is no meeting of its own and counts in
    /// full, and so does a hit that nothing flew into (<see cref="HitContext.ClosingSpeed"/> is null).
    /// </summary>
    public static float Of(float share, float launchSpeed, in HitContext context)
    {
        if (share == 0f || !(launchSpeed > 0f) || context.Kind != DamageKind.Direct || context.ClosingSpeed is not { } closing)
        {
            return 1f;
        }

        float scale = 1f + (share * ((closing / launchSpeed) - 1f));
        return float.IsFinite(scale) ? Mathf.Clamp(scale, 0f, Most) : 1f;
    }
}
