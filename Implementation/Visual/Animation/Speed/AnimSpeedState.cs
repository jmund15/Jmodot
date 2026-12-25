namespace Jmodot.Implementation.Visual.Animation.Speed;

/// <summary>
/// Per-instance animation speed state. Owned by the consumer.
/// Analogous to RotationState — Resources are stateless factories, state lives here.
/// </summary>
public struct AnimSpeedState
{
    /// <summary>Elapsed time since the consumer started (for time-based effects).</summary>
    public float ElapsedTime;

    /// <summary>
    /// Resolved velocity config (baseline + sensitivity). Populated at init by
    /// VelocityScaleModifier via CompositeAnimSpeedProfile pipeline.
    /// </summary>
    public ResolvedAnimSpeedConfig? ResolvedConfig;

    public static readonly AnimSpeedState Default = default;
}
