namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;
using Jmodot.Core.Stats;

/// <summary>
/// Abstract base for composable animation speed modifiers.
/// Each modifier returns its independent multiplier contribution.
/// The pipeline composes all multipliers: scale = 1.0 * mod1 * mod2 * ...
/// Multipliers are order-independent (multiplication is commutative).
/// </summary>
[GlobalClass, Tool]
public abstract partial class AnimSpeedModifier : Resource
{
    /// <summary>
    /// Called when the consumer starts. Resolves config, initializes modifier-specific state.
    /// Default: no modification.
    /// </summary>
    public virtual AnimSpeedState OnInitialize(AnimSpeedState state, IStatProvider? stats) => state;

    /// <summary>
    /// Called every physics frame. Updates modifier-specific state fields.
    /// NOTE: ElapsedTime is incremented by the pipeline, not individual modifiers.
    /// Default: no modification.
    /// </summary>
    public virtual AnimSpeedState OnTick(AnimSpeedState state, float delta) => state;

    /// <summary>
    /// Returns this modifier's multiplier contribution to the animation speed scale.
    /// The pipeline composes all multipliers: scale = 1.0 * mod1 * mod2 * ...
    /// Return 1.0 for "no effect" (identity element of multiplication).
    /// </summary>
    /// <param name="speed">The raw speed magnitude (for velocity-based modifiers).</param>
    /// <param name="state">Per-instance state for reading modifier-specific fields.</param>
    /// <returns>This modifier's multiplier contribution.</returns>
    public abstract float GetMultiplier(float speed, AnimSpeedState state);

    /// <summary>
    /// Extracts speed magnitude from velocity. Returns NaN if this modifier
    /// has no opinion (default). Pipeline uses first non-NaN result.
    /// </summary>
    public virtual float ExtractSpeed(Vector3 velocity) => float.NaN;
}
