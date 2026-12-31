namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;
using Jmodot.Core.Stats;

/// <summary>
/// Snapshot of resolved speed profile parameters — cached per instance.
/// Produced by VelocityScaleModifier.OnInitialize(), consumed per-frame.
/// </summary>
public readonly record struct ResolvedAnimSpeedConfig(float Baseline, float Sensitivity, float CurveMaxVelocity = 0f);

/// <summary>
/// Abstract base for animation speed profiles.
/// Subclasses define how movement speed maps to animation playback speed.
/// </summary>
[GlobalClass, Tool]
public abstract partial class AnimSpeedProfile : Resource
{
    /// <summary>
    /// Computes the animation speed scale given the current speed magnitude.
    /// Returns 1.0 for "normal" (native) animation speed.
    /// </summary>
    public abstract float GetAnimSpeedScale(float speed);

    /// <summary>
    /// Extracts the speed magnitude from a velocity vector.
    /// Base implementation uses full 3D magnitude.
    /// Velocity-based profiles override to support horizontal-only extraction.
    /// </summary>
    public virtual float ExtractSpeed(Vector3 velocity) => velocity.Length();

    /// <summary>
    /// Creates per-instance state when the consumer starts. Default: returns empty state.
    /// Override in stateful profiles (CompositeAnimSpeedProfile manages this for its modifiers).
    /// </summary>
    public virtual AnimSpeedState CreateState(IStatProvider? stats) => AnimSpeedState.Default;

    /// <summary>
    /// Per-frame state update. Default: no-op (stateless profiles like velocity).
    /// </summary>
    public virtual AnimSpeedState Tick(AnimSpeedState state, float delta) => state;

    /// <summary>
    /// Computes scale using per-instance state. Default: delegates to existing no-state method.
    /// This is the primary method consumers should call for state-aware profiles.
    /// </summary>
    public virtual float GetAnimSpeedScale(float speed, AnimSpeedState state)
        => GetAnimSpeedScale(speed);
}
