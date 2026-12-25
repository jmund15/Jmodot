namespace Jmodot.Core.AI.Perception;

using Identification;
using Implementation.AI.Perception.Strategies;
using Implementation.Shared;

/// <summary>
///     An immutable struct representing a single, stateless sensory event or "snapshot" in time.
///     It contains all context about a sensation at the moment it occurred. Sensors produce these
///     to be processed by the AIPerceptionManager.
/// </summary>
public readonly struct Percept3D
{
    // TODO: look at replacing Node3D with something more generic. Is identity enough info?
    // Currently there's no way to get the indentity's entity, it's just its label and categories.
    // That could be a valuable extension that allows us to get rid of 'Target'
    /// <summary>The entity that was perceived. Can be null for location-only percepts like sounds.</summary>
    public readonly Node3D? Target;

    /// <summary>The position where the sensation occurred or the last known position of the target.</summary>
    public readonly Vector3 LastKnownPosition;

    /// <summary>The velocity of the target at the moment of perception. For static objects, this will be Vector3.Zero.</summary>
    public readonly Vector3 LastKnownVelocity;

    /// <summary>The data-driven Identity of this percept (e.g., "Enemy.tres").</summary>
    public readonly Identity Identity = null!;

    /// <summary>The strength of the sensation, from 0.0 (barely perceived) to 1.0 (clearly perceived).</summary>
    public readonly float Confidence;

    /// <summary>The strategy defining how this memory should fade over time. Null means the percept names no decay of its own. <see cref="Jmodot.Implementation.AI.Perception.AIPerceptionManager3D"/> then applies its fallback decay; a <see cref="Perception3DInfo"/> built directly from a null strategy holds its last confidence and never fades.</summary>
    public readonly MemoryDecayStrategy? DecayStrategy;

    /// <summary>The game time in seconds (<see cref="GameClock.NowSeconds"/>) when this percept was generated.</summary>
    public readonly double Timestamp;

    /// <param name="timestamp">When the target was sensed. Leave it out for a sensation happening now.</param>
    public Percept3D(Node3D? target, Vector3 position, Vector3 velocity, Identity identity, float confidence,
        MemoryDecayStrategy? decayStrategy, double? timestamp = null)
    {
        this.Target = target;
        this.LastKnownPosition = position;
        this.LastKnownVelocity = velocity;
        this.Identity = identity;
        this.Confidence = Mathf.Clamp(confidence, 0.0f, 1.0f);
        this.DecayStrategy = decayStrategy;
        this.Timestamp = timestamp ?? GameClock.NowSeconds;
    }
}
