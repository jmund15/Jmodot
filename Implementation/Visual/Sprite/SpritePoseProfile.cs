namespace Jmodot.Implementation.Visual.Sprite;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.Shared;
using Jmodot.Core.Visual.Effects;
using Jmodot.Implementation.Shared.GodotExceptions;

/// <summary>
/// What a pose looks like: a crouch or stretch, a tremble and a tint, all under one ramp envelope.
/// Shared .tres; the role a pose plays (<see cref="SpritePoseKind"/>) is chosen where it is played.
/// </summary>
[GlobalClass, Tool]
public partial class SpritePoseProfile : Resource, IResourceConfigurationWarnings
{
    /// <summary>Scale multiplier at full ramp: X widens, Y squashes. (1, 1) leaves the sprite's shape alone.</summary>
    [Export] public Vector2 Scale { get; private set; } = Vector2.One;

    /// <summary>Horizontal tremble amplitude at full ramp, in sprite pixels (the unit of the sprite's offset).</summary>
    [Export(PropertyHint.Range, "0.0,20.0,0.1,suffix:px")]
    public float TremblePixels { get; private set; }

    /// <summary>Tremble frequency.</summary>
    [Export(PropertyHint.Range, "0.0,60.0,0.5,suffix:Hz")]
    public float TrembleHz { get; private set; }

    /// <summary>
    /// Tint played while the pose is live and stopped when it ends. Must blend as Override: the effect
    /// controller drops a Mix effect while any Override runs. Rank its priority above status tints and
    /// below the hit flash, and give it a duration at least as long as the pose it serves.
    /// </summary>
    [Export] public VisualEffect? Tint { get; private set; }

    /// <summary>Tilt about the sprite facing axis at full ramp, in degrees; a negative value leans the other way.</summary>
    [Export(PropertyHint.Range, "-180.0,180.0,0.5,suffix:deg")]
    public float Tilt { get; private set; }

    /// <summary>0 holds the tilt steady; above 0 it wobbles as a sine at this frequency (a stagger).</summary>
    [Export(PropertyHint.Range, "0.0,60.0,0.5,suffix:Hz")]
    public float TiltHz { get; private set; }

    /// <summary>Seconds to reach full ramp.</summary>
    [Export(PropertyHint.Range, "0.0,2.0,0.01,suffix:s")]
    public float RampIn { get; private set; } = 0.1f;

    /// <summary>Seconds to return to rest once the pose ends.</summary>
    [Export(PropertyHint.Range, "0.0,2.0,0.01,suffix:s")]
    public float RampOut { get; private set; } = 0.1f;

    /// <summary>True holds the pose until it is ended; false plays it once and ends it after the ramp-in.</summary>
    [Export] public bool Hold { get; private set; } = true;

    /// <summary>Throws when a field would produce a pose that cannot be sampled or a tint that never shows.</summary>
    /// <exception cref="ResourceConfigurationException">A scale that is non-finite or not positive, a negative
    /// ramp, tremble amplitude or frequency, a tilt beyond 180 degrees or a negative wobble frequency, or a Mix-blend tint.</exception>
    public void Validate()
    {
        if (ShapeFaults().Concat(NumberFaults()).FirstOrDefault() is { } fault)
        {
            throw new ResourceConfigurationException(fault, this);
        }
    }

    public string[] GetResourceConfigurationWarnings() => ShapeFaults().ToArray();

    private IEnumerable<string> ShapeFaults()
    {
        if (!IsPositiveFinite(Scale.X) || !IsPositiveFinite(Scale.Y))
        {
            yield return $"Pose scale {Scale} must be finite and positive on both axes.";
        }

        if (Tint is { BlendMode: VisualEffectBlendMode.Mix })
        {
            yield return "A pose tint must blend as Override; the effect controller drops a Mix tint while any Override runs.";
        }
    }

    // The setup walk already reports these from the fields' Range hints, so they are not warnings here.
    private IEnumerable<string> NumberFaults()
    {
        if (!IsNonNegativeFinite(RampIn) || !IsNonNegativeFinite(RampOut))
        {
            yield return $"Pose ramps (in {RampIn}, out {RampOut}) must be finite and not negative.";
        }

        if (!IsNonNegativeFinite(TremblePixels) || !IsNonNegativeFinite(TrembleHz))
        {
            yield return $"Pose tremble (amplitude {TremblePixels}, frequency {TrembleHz}) must be finite and not negative.";
        }

        if (!float.IsFinite(Tilt) || Mathf.Abs(Tilt) > 180f || !IsNonNegativeFinite(TiltHz))
        {
            yield return $"Pose tilt (degrees {Tilt}, frequency {TiltHz}) must be finite, within 180 degrees, with a frequency not negative.";
        }
    }

    private static bool IsPositiveFinite(float value) => float.IsFinite(value) && value > 0f;

    private static bool IsNonNegativeFinite(float value) => float.IsFinite(value) && value >= 0f;

    #region Test Helpers
#if TOOLS
    internal void SetForTest(Vector2 scale, float tremblePixels, float trembleHz, float rampIn, float rampOut, bool hold = true, float tilt = 0f, float tiltHz = 0f)
    {
        Tilt = tilt;
        TiltHz = tiltHz;
        Scale = scale;
        TremblePixels = tremblePixels;
        TrembleHz = trembleHz;
        RampIn = rampIn;
        RampOut = rampOut;
        Hold = hold;
    }

    internal void SetTintForTest(VisualEffect? tint) => Tint = tint;
#endif
    #endregion
}
