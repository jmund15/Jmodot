namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;
using Godot.Collections;
using Jmodot.Core.Combat.EffectDefinitions;
using Jmodot.Core.Math;
using Jmodot.Core.Stats;

/// <summary>
/// Self-contained velocity-based animation speed modifier.
/// Supports 3 derivation modes based on how many velocity BFVs are set:
///   Mode 0: No velocities → uses fallback baseline (8), manual Sensitivity
///   Mode 1: 1 velocity + manual Sensitivity → derives the missing baseline
///   Mode 2: 2 velocities → derives Sensitivity from known points
///   Mode 3: 3 velocities → derives Sensitivity, validates consistency
///
/// Core formula: speedScale = Pow(speed / baseline, sensitivity), clamped to [Min, Max].
/// Editor preview shows resolved baseline, velocity thresholds, effective sensitivity, and mode.
/// </summary>
[Tool]
[GlobalClass]
public partial class VelocityScaleModifier : AnimSpeedModifier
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
    private float _curveMaxVelocity = 16f;

    // --- Velocity BFVs (optional — mode detection based on which are non-null) ---

    /// <summary>Velocity where animation plays at its native speed (1.0x). Supports stat resolution.</summary>
    [Export]
    public BaseFloatValueDefinition? BaselineVelocity
    {
        get => _baselineVelocity;
        private set
        {
            ResourceExts.SetForwardedSlot(ref _baselineVelocity, value, SubResourceForward(), _maxScaleVelocity, _minScaleVelocity);
            OnEditorPropertyChanged();
        }
    }

    /// <summary>Velocity where MaxSpeedScale is reached. Supports stat resolution.</summary>
    [Export]
    public BaseFloatValueDefinition? MaxScaleVelocity
    {
        get => _maxScaleVelocity;
        private set
        {
            ResourceExts.SetForwardedSlot(ref _maxScaleVelocity, value, SubResourceForward(), _baselineVelocity, _minScaleVelocity);
            OnEditorPropertyChanged();
        }
    }

    /// <summary>Velocity where MinSpeedScale kicks in. Supports stat resolution.</summary>
    [Export]
    public BaseFloatValueDefinition? MinScaleVelocity
    {
        get => _minScaleVelocity;
        private set
        {
            ResourceExts.SetForwardedSlot(ref _minScaleVelocity, value, SubResourceForward(), _baselineVelocity, _maxScaleVelocity);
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

    [ExportGroup("Clamping")]

    [Export]
    public float MinSpeedScale
    {
        get => _minSpeedScale;
        private set
        {
            _minSpeedScale = value;
            OnEditorPropertyChanged();
        }
    }

    [Export]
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

    // --- Preview (always visible, read-only) ---

    [ExportGroup("")]
    [Export] public string PreviewMode { get; private set; } = "";
    [Export] public string PreviewBaseline { get; private set; } = "";
    [Export] public string PreviewMinVelocity { get; private set; } = "";
    [Export] public string PreviewMaxVelocity { get; private set; } = "";
    [Export] public string PreviewSensitivity { get; private set; } = "";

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

    [Export]
    public float CurveMaxVelocity
    {
        get => _curveMaxVelocity;
        private set
        {
            _curveMaxVelocity = value;
            OnEditorPropertyChanged();
        }
    }

    // =============================================
    // Modifier Pipeline API
    // =============================================

    public override AnimSpeedState OnInitialize(AnimSpeedState state, IStatProvider? stats)
    {
        float? baseVal = BaselineVelocity?.ResolveFloatValue(stats);
        float? maxVal = MaxScaleVelocity?.ResolveFloatValue(stats);
        float? minVal = MinScaleVelocity?.ResolveFloatValue(stats);

        VelocityAnimSpeedMath.ResolveEffectiveValues(
            baseVal, maxVal, minVal,
            Sensitivity, MinSpeedScale, MaxSpeedScale,
            out float baseline, out float sensitivity);

        state.ResolvedConfig = new ResolvedAnimSpeedConfig(baseline, sensitivity);
        return state;
    }

    public override float GetMultiplier(float speed, AnimSpeedState state)
    {
        if (!state.ResolvedConfig.HasValue)
        {
            // Fallback: resolve with null stats (should not happen after OnInitialize)
            var fallbackState = OnInitialize(AnimSpeedState.Default, null);
            return VelocityAnimSpeedMath.ComputeScale(
                speed, fallbackState.ResolvedConfig!.Value.Baseline,
                fallbackState.ResolvedConfig!.Value.Sensitivity,
                MinSpeedScale, MaxSpeedScale,
                OverrideShape, CurveMaxVelocity);
        }

        var config = state.ResolvedConfig.Value;
        return VelocityAnimSpeedMath.ComputeScale(
            speed, config.Baseline, config.Sensitivity,
            MinSpeedScale, MaxSpeedScale,
            OverrideShape, CurveMaxVelocity);
    }

    public override float ExtractSpeed(Vector3 velocity)
        => VelocityAnimSpeedMath.ExtractSpeed(velocity, UseHorizontalVelocityOnly);

    // =============================================
    // Editor Preview
    // =============================================

    public override void _ValidateProperty(Dictionary property)
    {
        var name = property["name"].AsStringName();

        // Preview fields are always read-only
        if (name == PropertyName.PreviewMode
            || name == PropertyName.PreviewBaseline
            || name == PropertyName.PreviewMinVelocity
            || name == PropertyName.PreviewMaxVelocity
            || name == PropertyName.PreviewSensitivity)
        {
            var usage = property["usage"].As<PropertyUsageFlags>() | PropertyUsageFlags.ReadOnly;
            property["usage"] = (int)usage;
        }

        // Sensitivity becomes read-only when ≥2 velocities are set
        if (name == PropertyName.Sensitivity && CountSetVelocities() >= 2)
        {
            var usage = property["usage"].As<PropertyUsageFlags>() | PropertyUsageFlags.ReadOnly;
            property["usage"] = (int)usage;
        }
    }

    private void OnEditorPropertyChanged()
    {
        if (Engine.IsEditorHint())
        {
            RecalculatePreview();
        }
    }

    private void OnSubResourceChanged()
    {
        if (Engine.IsEditorHint())
        {
            RecalculatePreview();
        }
    }

    private void RecalculatePreview()
    {
        if (OverrideShape != null)
        {
            PreviewMode = "Curve Override";
            PreviewBaseline = "(curve)";
            PreviewMinVelocity = "(curve)";
            PreviewMaxVelocity = "(curve)";
            PreviewSensitivity = "(curve)";
        }
        else
        {
            VelocityAnimSpeedMath.ResolveEffectiveValues(
                BaselineVelocity?.ResolveFloatValue(null),
                MaxScaleVelocity?.ResolveFloatValue(null),
                MinScaleVelocity?.ResolveFloatValue(null),
                Sensitivity, MinSpeedScale, MaxSpeedScale,
                out float baseline, out float sensitivity);

            int count = CountSetVelocities();
            bool isDefault = IsDefaultResolution(BaselineVelocity)
                          || IsDefaultResolution(MaxScaleVelocity)
                          || IsDefaultResolution(MinScaleVelocity);
            string suffix = isDefault ? " (default)" : "";

            float minVel = VelocityAnimSpeedMath.ComputeVelocityForScale(MinSpeedScale, baseline, sensitivity);
            float maxVel = VelocityAnimSpeedMath.ComputeVelocityForScale(MaxSpeedScale, baseline, sensitivity);

            PreviewMode = count switch
            {
                0 => "Fallback (no velocities set)",
                1 => "1 velocity + manual sensitivity",
                2 => "2 velocities → sensitivity derived",
                _ => "3 velocities → sensitivity derived + validated"
            };

            PreviewBaseline = $"{baseline:F1}{suffix}";
            PreviewMinVelocity = float.IsNaN(minVel) ? "N/A (sensitivity=0)" : $"{minVel:F1}";
            PreviewMaxVelocity = float.IsNaN(maxVel) ? "N/A (sensitivity=0)" : $"{maxVel:F1}";
            PreviewSensitivity = count >= 2 ? $"{sensitivity:F3} (derived)" : $"{sensitivity:F3} (manual)";
        }

        NotifyPropertyListChanged();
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
        _curveMaxVelocity = curveMaxVelocity;
    }
#endif
}
