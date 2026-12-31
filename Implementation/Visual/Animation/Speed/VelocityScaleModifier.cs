namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;
using Godot.Collections;
using Jmodot.Core.Combat.EffectDefinitions;
using Jmodot.Core.Math;
using Jmodot.Core.Shared;
using Jmodot.Core.Stats;

/// <summary>
/// Self-contained velocity-based animation speed modifier.
/// How many velocities are set decides how the curve is worked out:
///   0: fallback baseline (8 units/s), manual Sensitivity
///   1: manual Sensitivity, derives the missing baseline
///   2: derives Sensitivity from the two points
///   3: derives Sensitivity from the baseline and the max; the min velocity is not read
///
/// Core formula: speedScale = Pow(speed / baseline, sensitivity), clamped to [Min, Max].
/// Editor preview shows resolved baseline, velocity thresholds, effective sensitivity, and mode.
/// </summary>
[Tool]
[GlobalClass]
public partial class VelocityScaleModifier : AnimSpeedModifier, IResourceConfigurationWarnings
{
    // --- Manual backing fields for auto-update ---

    private BaseFloatValueDefinition? _baselineVelocity;
    private BaseFloatValueDefinition? _maxScaleVelocity;
    private BaseFloatValueDefinition? _minScaleVelocity;
    private float _sensitivity = 1.0f;
    private float _minSpeedScale = 0.3f;
    private float _maxSpeedScale = 2.0f;
    private bool _useHorizontalVelocityOnly = true;
    private CurveShape? _overrideShape;
    private BaseFloatValueDefinition? _curveMaxVelocity;

    // --- Velocity BFVs (optional — mode detection based on which are non-null) ---

    /// <summary>
    /// The body's speed, in the game's own units per second, at which the clip plays at its own speed (1x). May follow a stat.
    /// </summary>
    [Export]
    public BaseFloatValueDefinition? BaselineVelocity
    {
        get => _baselineVelocity;
        private set
        {
            ResourceExts.SetForwardedSlot(ref _baselineVelocity, value, SubResourceForward(), _maxScaleVelocity, _minScaleVelocity, _curveMaxVelocity);
            OnEditorPropertyChanged();
        }
    }

    /// <summary>The body's speed, in the game's own units per second, at which Max Speed Scale is reached. May follow a stat.</summary>
    [Export]
    public BaseFloatValueDefinition? MaxScaleVelocity
    {
        get => _maxScaleVelocity;
        private set
        {
            ResourceExts.SetForwardedSlot(ref _maxScaleVelocity, value, SubResourceForward(), _baselineVelocity, _minScaleVelocity, _curveMaxVelocity);
            OnEditorPropertyChanged();
        }
    }

    /// <summary>
    /// The body's speed, in the game's own units per second, at which Min Speed Scale is reached. May follow a stat. Not read when
    /// Baseline Velocity and Max Scale Velocity are both set.
    /// </summary>
    [Export]
    public BaseFloatValueDefinition? MinScaleVelocity
    {
        get => _minScaleVelocity;
        private set
        {
            ResourceExts.SetForwardedSlot(ref _minScaleVelocity, value, SubResourceForward(), _baselineVelocity, _maxScaleVelocity, _curveMaxVelocity);
            OnEditorPropertyChanged();
        }
    }

    /// <summary>
    /// Controls velocity sensitivity. Manual when &lt;2 velocities are set; derived (read-only) when ≥2.
    /// 0=constant, 0.5=gentle, 1.0=linear (default), 1.5=responsive.
    /// </summary>
    [Export(PropertyHint.Range, "0,2,0.05")]
    public float Sensitivity
    {
        get => _sensitivity;
        private set
        {
            _sensitivity = value;
            OnEditorPropertyChanged();
        }
    }

    // --- Clamping ---

    /// <summary>The lowest multiplier this modifier gives, as a multiple of the clip's own speed.</summary>
    [ExportGroup("Clamping")]
    [Export(PropertyHint.Range, "0,4,0.05,or_greater")]
    public float MinSpeedScale
    {
        get => _minSpeedScale;
        private set
        {
            _minSpeedScale = value;
            OnEditorPropertyChanged();
        }
    }

    /// <summary>The highest multiplier this modifier gives, as a multiple of the clip's own speed.</summary>
    [Export(PropertyHint.Range, "0,8,0.05,or_greater")]
    public float MaxSpeedScale
    {
        get => _maxSpeedScale;
        private set
        {
            _maxSpeedScale = value;
            OnEditorPropertyChanged();
        }
    }

    /// <summary>true = only use X/Z magnitude (ignores vertical/gravity). false = full 3D velocity.</summary>
    [Export]
    public bool UseHorizontalVelocityOnly
    {
        get => _useHorizontalVelocityOnly;
        private set
        {
            _useHorizontalVelocityOnly = value;
            OnEditorPropertyChanged();
        }
    }

    // --- Preview: worked out on each read and never saved. The empty setters take and drop an old saved line.

    /// <summary>How the curve is being worked out from what is set.</summary>
    [ExportGroup("")]
    [Export] public string PreviewMode { get => Describe().Mode; private set { } }

    /// <summary>The body's speed, in the game's own units per second, at which the clip plays at its own speed.</summary>
    [Export] public string PreviewBaseline { get => Describe().Baseline; private set { } }

    /// <summary>The body's speed, in the game's own units per second, at which Min Speed Scale is reached.</summary>
    [Export] public string PreviewMinVelocity { get => Describe().MinVelocity; private set { } }

    /// <summary>The body's speed, in the game's own units per second, at which Max Speed Scale is reached.</summary>
    [Export] public string PreviewMaxVelocity { get => Describe().MaxVelocity; private set { } }

    /// <summary>The sensitivity in use, and whether it was typed in or worked out from the velocities.</summary>
    [Export] public string PreviewSensitivity { get => Describe().Sensitivity; private set { } }

    // --- Advanced Override ---

    /// <summary>When set, bypasses the power function. X: 0→1 maps to 0→CurveMaxVelocity. Y: speed scale.</summary>
    [ExportGroup("Advanced Override")]
    [Export]
    public CurveShape? OverrideShape
    {
        get => _overrideShape;
        private set
        {
            _overrideShape = value;
            OnEditorPropertyChanged();
        }
    }

    /// <summary>
    /// The body's speed, in the game's own units per second, at the right end of Override Shape. May follow a stat. Empty or 0 uses
    /// the curve's right end at any speed.
    /// </summary>
    [Export]
    public BaseFloatValueDefinition? CurveMaxVelocity
    {
        get => _curveMaxVelocity;
        private set
        {
            ResourceExts.SetForwardedSlot(ref _curveMaxVelocity, value, SubResourceForward(),
                _baselineVelocity, _maxScaleVelocity, _minScaleVelocity);
            OnEditorPropertyChanged();
        }
    }

    // =============================================
    // Modifier Pipeline API
    // =============================================

    public override AnimSpeedState OnInitialize(AnimSpeedState state, IStatProvider? stats)
    {
        state.Data = Resolve(stats);
        return state;
    }

    public override float GetMultiplier(float speed, AnimSpeedState state)
    {
        // A consumer that never created a state gets the values without stats.
        var config = state.Data as ResolvedAnimSpeedConfig? ?? Resolve(null);
        return VelocityAnimSpeedMath.ComputeScale(
            speed, config.Baseline, config.Sensitivity,
            MinSpeedScale, MaxSpeedScale,
            OverrideShape, config.CurveMaxVelocity);
    }

    private ResolvedAnimSpeedConfig Resolve(IStatProvider? stats)
    {
        VelocityAnimSpeedMath.ResolveEffectiveValues(
            BaselineVelocity?.ResolveFloatValue(stats),
            MaxScaleVelocity?.ResolveFloatValue(stats),
            MinScaleVelocity?.ResolveFloatValue(stats),
            Sensitivity, MinSpeedScale, MaxSpeedScale,
            out float baseline, out float sensitivity);

        return new ResolvedAnimSpeedConfig(baseline, sensitivity, CurveMaxVelocity?.ResolveFloatValue(stats) ?? 0f);
    }

    public override float ExtractSpeed(Vector3 velocity)
        => VelocityAnimSpeedMath.ExtractSpeed(velocity, UseHorizontalVelocityOnly);

    // =============================================
    // Editor Preview
    // =============================================

    public override void _ValidateProperty(Dictionary property)
    {
        var name = property["name"].AsStringName();

        // Preview fields are read-only and derived, so they are shown and not stored.
        if (name == PropertyName.PreviewMode
            || name == PropertyName.PreviewBaseline
            || name == PropertyName.PreviewMinVelocity
            || name == PropertyName.PreviewMaxVelocity
            || name == PropertyName.PreviewSensitivity)
        {
            var usage = property["usage"].As<PropertyUsageFlags>() & ~PropertyUsageFlags.Storage;
            property["usage"] = (int)(usage | PropertyUsageFlags.ReadOnly);
        }

        // Sensitivity becomes read-only when ≥2 velocities are set
        if (name == PropertyName.Sensitivity && CountSetVelocities() >= 2)
        {
            var usage = property["usage"].As<PropertyUsageFlags>() | PropertyUsageFlags.ReadOnly;
            property["usage"] = (int)usage;
        }
    }

    public string[] GetResourceConfigurationWarnings()
    {
        var warnings = new System.Collections.Generic.List<string>();
        if (CountSetVelocities() == 3)
        {
            warnings.Add("Min Scale Velocity is not read: Baseline Velocity and Max Scale Velocity set the curve on their own. Clear one of the three.");
        }
        if (OverrideShape != null && CurveMaxVelocity == null)
        {
            warnings.Add("Override Shape needs Curve Max Velocity, the speed at its right end. Without it the clip plays at the curve's right end at any speed.");
        }
        if (MinSpeedScale > MaxSpeedScale)
        {
            warnings.Add($"Min Speed Scale ({MinSpeedScale}) is above Max Speed Scale ({MaxSpeedScale}). They are read the other way round until one is changed.");
        }
        return warnings.ToArray();
    }

    private void OnEditorPropertyChanged()
    {
        if (Engine.IsEditorHint())
        {
            NotifyPropertyListChanged();
        }
    }

    private void OnSubResourceChanged() => OnEditorPropertyChanged();

    private (string Mode, string Baseline, string MinVelocity, string MaxVelocity, string Sensitivity) Describe()
    {
        if (OverrideShape != null)
        {
            return ("Curve Override", "(curve)", "(curve)", "(curve)", "(curve)");
        }

        var config = Resolve(null);
        int count = CountSetVelocities();
        bool isDefault = IsDefaultResolution(BaselineVelocity)
                      || IsDefaultResolution(MaxScaleVelocity)
                      || IsDefaultResolution(MinScaleVelocity);
        string suffix = isDefault ? " (default)" : "";

        float minVel = VelocityAnimSpeedMath.ComputeVelocityForScale(MinSpeedScale, config.Baseline, config.Sensitivity);
        float maxVel = VelocityAnimSpeedMath.ComputeVelocityForScale(MaxSpeedScale, config.Baseline, config.Sensitivity);

        string mode = count switch
        {
            0 => "Fallback (no velocities set)",
            1 => "1 velocity + manual sensitivity",
            2 => "2 velocities → sensitivity derived",
            _ => "3 velocities → sensitivity derived; Min Scale Velocity is not read"
        };

        return (mode,
            $"{config.Baseline:F1}{suffix}",
            float.IsNaN(minVel) ? "N/A (sensitivity=0)" : $"{minVel:F1}",
            float.IsNaN(maxVel) ? "N/A (sensitivity=0)" : $"{maxVel:F1}",
            count >= 2 ? $"{config.Sensitivity:F3} (derived)" : $"{config.Sensitivity:F3} (manual)");
    }

    private int CountSetVelocities()
    {
        int count = 0;
        if (BaselineVelocity != null) { count++; }
        if (MaxScaleVelocity != null) { count++; }
        if (MinScaleVelocity != null) { count++; }
        return count;
    }

    /// <summary>
    /// Checks if a BFV is stat-driven (AttributeFloatDefinition), meaning the preview
    /// shows the DefaultValue rather than a live stat value.
    /// </summary>
    private static bool IsDefaultResolution(BaseFloatValueDefinition? bfv)
    {
        return bfv is AttributeFloatDefinition;
    }

    private Callable SubResourceForward() => new(this, MethodName.OnSubResourceChanged);

    // =============================================
    // Test Helpers
    // =============================================
#if TOOLS

    /// <summary>Test helper — sets fields that are normally [Export]-driven.</summary>
    internal void SetTestValues(
        BaseFloatValueDefinition? baseline,
        BaseFloatValueDefinition? maxScaleVel,
        BaseFloatValueDefinition? minScaleVel,
        float sensitivity, float min, float max)
    {
        // Bypass property setters to avoid editor preview calls during test setup
        _baselineVelocity = baseline;
        _maxScaleVelocity = maxScaleVel;
        _minScaleVelocity = minScaleVel;
        _sensitivity = sensitivity;
        _minSpeedScale = min;
        _maxSpeedScale = max;
    }

    /// <summary>Test helper — sets override shape fields.</summary>
    internal void SetTestShape(CurveShape? shape, float curveMaxVelocity)
    {
        _overrideShape = shape;
        _curveMaxVelocity = new ConstantFloatDefinition(curveMaxVelocity);
    }
#endif
}
