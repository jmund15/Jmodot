namespace Jmodot.Implementation.Visual.Animation.Speed;

using System;
using Godot;
using Jmodot.Core.Stats;

/// <summary>
/// How the pipeline composes modifier contributions into the final scale.
/// </summary>
public enum AnimSpeedCompositionMode
{
    /// <summary>scale = 1.0 * mod1 * mod2 * ... (default, order-independent)</summary>
    Multiply,

    /// <summary>scale = mean(mod1, mod2, ...) — gentler blending, prevents compounding</summary>
    Average,

    /// <summary>scale = max(mod1, mod2, ...) — strongest contribution wins</summary>
    TakeMax,

    /// <summary>scale = min(mod1, mod2, ...) — weakest contribution wins</summary>
    TakeMin
}

/// <summary>
/// Composable animation speed profile using a flat modifier pipeline.
/// Each modifier returns its independent contribution; the pipeline composes them
/// according to the selected composition mode.
///
/// Pipeline: scale = Compose(mod1, mod2, ...) → freeze/clamp
///
/// FreezeWhenBelowMin is a global pipeline behavior (not per-modifier).
/// ElapsedTime is incremented by the pipeline, not individual modifiers.
/// </summary>
[GlobalClass, Tool]
public partial class CompositeAnimSpeedProfile : AnimSpeedProfile
{
    [Export] public Godot.Collections.Array<AnimSpeedModifier> Modifiers { get; private set; } = new();
    [Export] private AnimSpeedCompositionMode _compositionMode = AnimSpeedCompositionMode.Multiply;

    [ExportGroup("Clamping")]
    [Export] private float _minScale = 0.1f;
    [Export] private float _maxScale = 4.0f;

    /// <summary>
    /// When true, freezes animation (returns 0) if the final scale falls below _minScale.
    /// When false, clamps to _minScale instead.
    /// </summary>
    [Export] private bool _freezeWhenBelowMin;

    // --- Factory ---

    public override AnimSpeedState CreateState(IStatProvider? stats)
    {
        var state = AnimSpeedState.Default;
        foreach (var mod in Modifiers)
        {
            state = mod.OnInitialize(state, stats);
        }
        return state;
    }

    // --- Per-frame ---

    public override AnimSpeedState Tick(AnimSpeedState state, float delta)
    {
        // Pipeline owns time tracking — single increment, read by all modifiers
        state.ElapsedTime += delta;
        foreach (var mod in Modifiers)
        {
            state = mod.OnTick(state, delta);
        }
        return state;
    }

    // --- Scale computation ---

    public override float GetAnimSpeedScale(float speed)
    {
        // Legacy path (no state) — run pipeline with default state
        return GetAnimSpeedScale(speed, AnimSpeedState.Default);
    }

    public override float GetAnimSpeedScale(float speed, AnimSpeedState state)
    {
        float scale = ComposeModifiers(speed, state);

        // Global freeze: if scale dropped below min threshold, return 0
        if (_freezeWhenBelowMin && scale < _minScale) { return 0f; }

        return Math.Clamp(scale, _minScale, _maxScale);
    }

    private float ComposeModifiers(float speed, AnimSpeedState state)
    {
        if (Modifiers.Count == 0) { return 1.0f; }

        switch (_compositionMode)
        {
            case AnimSpeedCompositionMode.Average:
            {
                float sum = 0f;
                foreach (var mod in Modifiers) { sum += mod.GetMultiplier(speed, state); }
                return sum / Modifiers.Count;
            }
            case AnimSpeedCompositionMode.TakeMax:
            {
                float max = float.MinValue;
                foreach (var mod in Modifiers) { max = Math.Max(max, mod.GetMultiplier(speed, state)); }
                return max;
            }
            case AnimSpeedCompositionMode.TakeMin:
            {
                float min = float.MaxValue;
                foreach (var mod in Modifiers) { min = Math.Min(min, mod.GetMultiplier(speed, state)); }
                return min;
            }
            default: // Multiply
            {
                float scale = 1.0f;
                foreach (var mod in Modifiers) { scale *= mod.GetMultiplier(speed, state); }
                return scale;
            }
        }
    }

    // --- Speed extraction ---

    public override float ExtractSpeed(Vector3 velocity)
    {
        // First modifier that returns a valid speed wins
        foreach (var mod in Modifiers)
        {
            float speed = mod.ExtractSpeed(velocity);
            if (!float.IsNaN(speed)) { return speed; }
        }
        return base.ExtractSpeed(velocity);
    }

#if TOOLS
    /// <summary>Test helper — sets fields that are normally [Export]-driven.</summary>
    internal void SetTestValues(
        float minScale = 0.1f,
        float maxScale = 4.0f,
        bool freezeWhenBelowMin = false,
        AnimSpeedCompositionMode compositionMode = AnimSpeedCompositionMode.Multiply,
        params AnimSpeedModifier[] modifiers)
    {
        _minScale = minScale;
        _maxScale = maxScale;
        _freezeWhenBelowMin = freezeWhenBelowMin;
        _compositionMode = compositionMode;
        Modifiers = new Godot.Collections.Array<AnimSpeedModifier>();
        foreach (var mod in modifiers) { Modifiers.Add(mod); }
    }
#endif
}
