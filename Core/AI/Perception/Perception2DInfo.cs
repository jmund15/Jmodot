namespace Jmodot.Core.AI.Perception;

using System.Diagnostics.CodeAnalysis;
using Identification;
using Implementation.AI.Perception.Strategies;
using Implementation.Shared;

/// <summary>
///     A stateful class representing an AI's "living memory" of a single target. It is created
///     and managed by the AIPerceptionManager and applies a decay strategy to its confidence,
///     providing a dynamic and realistic memory model.
/// </summary>
public class Perception2DInfo
{
    private float _baseConfidence;
    private MemoryDecayStrategy? _decayStrategy;

    public Perception2DInfo(Percept2D initialPercept2D)
    {
        // The managers drop a percept without a target before they make a memory.
        this.Target = initialPercept2D.Target!;
        this.Update(initialPercept2D);
    }

    /// <summary>The target Node this memory pertains to.</summary>
    public Node2D Target { get; }

    public Vector2 LastKnownPosition { get; private set; }
    public Vector2 LastKnownVelocity { get; private set; }
    public Identity Identity { get; private set; }
    public double LastUpdateTime { get; private set; }

    /// <summary>
    ///     Calculates and returns the current, time-decayed confidence for this memory. This is an
    ///     efficient, on-demand property that performs the calculation only when asked.
    /// </summary>
    public float CurrentConfidence =>
        this._decayStrategy?.CalculateConfidence(this._baseConfidence,
            (float)(GameClock.NowSeconds - this.LastUpdateTime)) ?? this._baseConfidence;

    /// <summary>Returns true if the memory is still considered active (confidence is above zero).</summary>
    public bool IsActive => this.CurrentConfidence > 0.001f; // Use a small epsilon to avoid floating point issues.

    /// <summary>Updates the memory record with information from a new, incoming percept.</summary>
    [MemberNotNull(nameof(Identity))]
    public void Update(Percept2D latestPercept2D)
    {
        this.LastKnownPosition = latestPercept2D.LastKnownPosition;
        this.LastKnownVelocity = latestPercept2D.LastKnownVelocity;
        this.Identity = latestPercept2D.Identity;
        this._baseConfidence = latestPercept2D.Confidence;
        this._decayStrategy = latestPercept2D.DecayStrategy;
        this.LastUpdateTime = latestPercept2D.Timestamp;
    }
}
