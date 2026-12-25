namespace Jmodot.Implementation.Visual.Animation.Speed;

using System;
using Godot;
using Jmodot.Core.Shared;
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
public partial class CompositeAnimSpeedProfile : AnimSpeedProfile, IResourceConfigurationWarnings
{
    /// <summary>
    /// Each one gives its own multiplier of the clip speed, and Composition Mode puts them together. An
    /// empty slot is passed over. With none filled the clip plays at its own speed.
    /// </summary>
    [Export] public Godot.Collections.Array<AnimSpeedModifier> Modifiers { get; private set; } = new();

    /// <summary>How the multipliers of the Modifiers become one.</summary>
    [Export] private AnimSpeedCompositionMode _compositionMode = AnimSpeedCompositionMode.Multiply;

    /// <summary>The lowest clip speed this profile gives, as a multiple of the clip's own.</summary>
    [ExportGroup("Clamping")]
    [Export(PropertyHint.Range, "0,4,0.05,or_greater")] private float _minScale = 0.1f;

    /// <summary>The highest clip speed this profile gives, as a multiple of the clip's own.</summary>
    [Export(PropertyHint.Range, "0,8,0.05,or_greater")] private float _maxScale = 4.0f;

    /// <summary>
    /// When true, freezes animation (returns 0) if the final scale falls below _minScale.
    /// When false, clamps to _minScale instead.
    /// </summary>
    [Export] private bool _freezeWhenBelowMin;

    public string[] GetResourceConfigurationWarnings() => _minScale > _maxScale
        ? new[] { $"Min Scale ({_minScale}) is above Max Scale ({_maxScale}). They are read the other way round until one is changed." }
        : Array.Empty<string>();

    // --- Factory ---

    public override AnimSpeedState CreateState(IStatProvider? stats)
    {
        var state = AnimSpeedState.Default;
        state.PerModifier = new AnimSpeedState[Modifiers.Count];
        for (int i = 0; i < Modifiers.Count; i++)
        {
            if (Modifiers[i] is { } mod) { state.PerModifier[i] = mod.OnInitialize(AnimSpeedState.Default, stats); }
        }
        return state;
    }

    // --- Per-frame ---

    /// <summary>
    /// Advances time and every modifier's state. The returned state shares the modifiers' states with the one
    /// passed in, so a consumer keeps the returned one and drops the other.
    /// </summary>
    public override AnimSpeedState Tick(AnimSpeedState state, float delta)
    {
        // Pipeline owns time tracking — single increment, read by all modifiers
        state.ElapsedTime += delta;
        state.PerModifier ??= new AnimSpeedState[Modifiers.Count];
        for (int i = 0; i < Modifiers.Count && i < state.PerModifier.Length; i++)
        {
            if (Modifiers[i] is { } mod) { state.PerModifier[i] = mod.OnTick(StateOf(state, i), delta); }
        }
        return state;
    }

    private static AnimSpeedState StateOf(AnimSpeedState state, int index)
    {
        var own = state.PerModifier is { } all && index < all.Length ? all[index] : AnimSpeedState.Default;
        own.ElapsedTime = state.ElapsedTime;
        return own;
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
        float lowest = Math.Min(_minScale, _maxScale);

        // Global freeze: if scale dropped below min threshold, return 0
        if (_freezeWhenBelowMin && scale < lowest) { return 0f; }

        return Math.Clamp(scale, lowest, Math.Max(_minScale, _maxScale));
    }

    private float ComposeModifiers(float speed, AnimSpeedState state)
    {
        float composed = 0f;
        int filled = 0;
        for (int i = 0; i < Modifiers.Count; i++)
        {
            if (Modifiers[i] is not { } mod) { continue; }

            float multiplier = mod.GetMultiplier(speed, StateOf(state, i));
            composed = filled++ == 0 ? multiplier : _compositionMode switch
            {
                AnimSpeedCompositionMode.Average => composed + multiplier,
                AnimSpeedCompositionMode.TakeMax => Math.Max(composed, multiplier),
                AnimSpeedCompositionMode.TakeMin => Math.Min(composed, multiplier),
                _ => composed * multiplier
            };
        }

        if (filled == 0) { return 1.0f; }
        return _compositionMode == AnimSpeedCompositionMode.Average ? composed / filled : composed;
    }

    // --- Speed extraction ---

    public override float ExtractSpeed(Vector3 velocity)
    {
        // First modifier that returns a valid speed wins
        foreach (var mod in Modifiers)
        {
            float speed = mod?.ExtractSpeed(velocity) ?? float.NaN;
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
