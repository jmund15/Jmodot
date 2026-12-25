namespace Jmodot.Implementation.AI.Navigation.SteeringModifiers;

using System.Collections.Generic;
using BB;
using Core.AI.BB;
using Core.AI.Navigation.SteeringModifiers;
using Shared;

/// <summary>
///     Modifies the output of a steering consideration by applying a time-varying noise value.
///     This can make an AI's behavior less predictable and more organic, simulating shifts in
///     mood or focus. For example, it can make an "avoid walls" consideration sometimes more
///     potent (cautious AI) and sometimes less potent (brave AI).
/// </summary>
[GlobalClass, Tool]
public partial class NoiseSteeringModifier3D : SteeringConsiderationModifier3D
{
    /// <summary>The steering's average multiplier. 1 leaves it unchanged.</summary>
    [ExportGroup("Influence Clamping")]
    [Export(PropertyHint.Range, "0.0, 2.0, 0.05")]
    private float _baseInfluence = 1.0f;

    /// <summary>The multiplier never rises above this.</summary>
    [Export(PropertyHint.Range, "1.0, 3.0, 0.05")]
    private float _maxInfluence = 1.5f;

    /// <summary>The multiplier never drops below this.</summary>
    [Export(PropertyHint.Range, "0.0, 1.0, 0.05")]
    private float _minInfluence = 0.5f;

    /// <summary>The noise that makes the steering waver. Empty turns this whole modifier off.</summary>
    [ExportGroup("Noise Configuration")]
    [Export]
    private FastNoiseLite _noise = null!;

    /// <summary>How far the multiplier wavers either side of Base Influence. 0 is steady.</summary>
    [Export(PropertyHint.Range, "0.0, 1.0, 0.01")]
    private float _noiseIntensity = 0.2f;

    /// <summary>How fast it wavers. Larger values change more quickly.</summary>
    [Export] private float _noiseTimeScale = 0.5f;

    public override void Modify(ref Dictionary<Vector3, float> scores, SteeringDecisionContext3D context, IBlackboard blackboard)
    {
        if (this._noise == null)
        {
            return;
        }

        // Get a noise value between -1 and 1
        // One resource serves many creatures; the seed keeps them out of step.
        var phase = blackboard != null && blackboard.TryGet(BBDataSig.EntitySeed, out int seed)
            ? SeedManager.DeriveMillionth(seed, SeedKinds.SteeringNoise) / 1000f
            : 0f;
        var time = (float)(GameClock.NowSeconds * this._noiseTimeScale) + phase;
        var noiseValue = this._noise.GetNoise1D(time);

        // Calculate the final influence multiplier
        var influence = this._baseInfluence + noiseValue * this._noiseIntensity;
        var clampedInfluence = Mathf.Clamp(influence, this._minInfluence, this._maxInfluence);

        // Apply the multiplier to all scores produced by the consideration
        var keys = new List<Vector3>(scores.Keys);
        foreach (var key in keys)
        {
            scores[key] *= clampedInfluence;
        }
    }
}
