namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;

/// <summary>
/// Time-based decay modifier that transitions from an initial scale to a target over time.
/// Returns its independent multiplier contribution — pipeline owns composition.
///
/// ElapsedTime is managed by the pipeline — this modifier only reads it.
/// </summary>
[GlobalClass, Tool]
public partial class TimeDecayModifier : AnimSpeedModifier
{
    /// <summary>Starting multiplier.</summary>
    [Export] private float _initialScale = 2.0f;

    /// <summary>Multiplier after decay completes.</summary>
    [Export] private float _targetScale = 1.0f;

    /// <summary>Seconds to transition from initial to target.</summary>
    [Export] private float _decayDuration = 2.0f;

    /// <summary>Optional easing curve. Null = linear interpolation.</summary>
    [Export] private Curve? _decayCurve;

    /// <summary>Floor — computed multiplier won't go below this.</summary>
    [Export] private float _minimumScale = 0.5f;

    // NOTE: OnTick is NOT overridden — pipeline owns ElapsedTime increment.
    // This prevents double-counting when multiple time-based modifiers exist.

    public override float GetMultiplier(float speed, AnimSpeedState state)
    {
        float t = TimeDecayAnimSpeedMath.NormalizeTime(state.ElapsedTime, _decayDuration);
        if (_decayCurve != null) { t = _decayCurve.Sample(t); }
        return TimeDecayAnimSpeedMath.ComputeScale(
            t, _initialScale, _targetScale, _minimumScale);
    }

#if TOOLS
    /// <summary>Test helper — sets fields that are normally [Export]-driven.</summary>
    internal void SetTestValues(
        float initialScale, float targetScale,
        float decayDuration, float minimumScale,
        Curve? decayCurve = null)
    {
        _initialScale = initialScale;
        _targetScale = targetScale;
        _decayDuration = decayDuration;
        _minimumScale = minimumScale;
        _decayCurve = decayCurve;
    }
#endif
}
