namespace Jmodot.Implementation.Movement.Quirks;

using System;
using Core.AI.BB;
using Core.Movement.Quirks;
using Core.Shared;
using Core.Stats;
using Implementation.AI.BB;
using Shared;
using Attribute = Jmodot.Core.Stats.Attribute;

/// <summary>
/// Snaps the agent sideways off its intended heading at randomized intervals, alternating sides.
/// The recovery half is free: the movement strategy hauls velocity back toward the desired
/// direction, so a jerk self-cancels without a tween or a state machine.
/// </summary>
[GlobalClass, Tool]
public partial class LateralJerkQuirk3D : MovementQuirk3D
{
    /// <summary>Shortest gap between jerks, in seconds.</summary>
    [Export(PropertyHint.Range, "0.05, 5.0, 0.05")] private float _minInterval = 0.25f;

    /// <summary>Longest gap between jerks, in seconds.</summary>
    [Export(PropertyHint.Range, "0.05, 5.0, 0.05")] private float _maxInterval = 1.0f;

    /// <summary>Sideways impulse magnitude, in units per second. Negative would invert the alternation.</summary>
    [Export(PropertyHint.Range, "0.0, 20.0, 0.1, or_greater")] private float _impulseMagnitude = 4.0f;

    /// <summary>
    /// Horizontal speed the agent must exceed before jerks fire — keeps them out of windups.
    /// Negative would defeat the gate entirely, so the range floors at zero.
    /// </summary>
    [Export(PropertyHint.Range, "0.0, 10.0, 0.1")] private float _minSpeed = 0.5f;

    /// <summary>
    /// The body's walk speed stat: whatever slows it slows the jerk by the same share. Empty leaves the jerk at
    /// full strength under every slow.
    /// </summary>
    [Export] private Attribute? _walkSpeedAttribute;

    public override MovementQuirkRuntime CreateRuntime(IBlackboard? blackboard, IRng rng)
    {
        return new LateralJerkRuntime(rng)
        {
            Blackboard = blackboard,
            TimeUntilNextJerk = rng.GetRndInRange(MinIntervalBound, MaxIntervalBound),
            Side = rng.GetRndSign(),
        };
    }

    public override void Tick(MovementQuirkRuntime runtime, in MovementQuirkContext3D ctx, float delta)
    {
        if (runtime is not LateralJerkRuntime jerk) { return; }

        var flatDirection = new Vector3(ctx.DesiredDirection.X, 0f, ctx.DesiredDirection.Z);
        if (flatDirection.IsZeroApprox()) { return; }

        var flatVelocity = new Vector3(ctx.AgentVelocity.X, 0f, ctx.AgentVelocity.Z);
        if (flatVelocity.Length() < _minSpeed) { return; }

        // The countdown runs only on gated-in frames, so an idle agent cannot bank intervals and
        // discharge them the moment it starts moving.
        jerk.TimeUntilNextJerk -= delta;
        if (jerk.TimeUntilNextJerk > 0f) { return; }

        jerk.TimeUntilNextJerk = jerk.Rng.GetRndInRange(MinIntervalBound, MaxIntervalBound);

        var lateral = flatDirection.Normalized().Cross(Vector3.Up) * jerk.Side;
        jerk.Side = -jerk.Side;

        ctx.Movement.ApplyImpulse(lateral * (_impulseMagnitude * SlowFactorOf(jerk)));
        JmoLogger.Debug(this, $"[Quirk] LateralJerk fired: side={(jerk.Side < 0 ? "right" : "left")}, " +
            $"impulse={_impulseMagnitude:F1}, speed={flatVelocity.Length():F2}, nextIn={jerk.TimeUntilNextJerk:F2}s");
    }

    private float SlowFactorOf(LateralJerkRuntime jerk)
        => _walkSpeedAttribute != null && jerk.Blackboard != null
            && jerk.Blackboard.TryGet<IStatProvider>(BBDataSig.Stats, out var stats) && stats != null
                ? stats.SlowFactor(_walkSpeedAttribute)
                : 1f;

    private float MinIntervalBound => Math.Min(_minInterval, _maxInterval);

    private float MaxIntervalBound => Math.Max(_minInterval, _maxInterval);

    #region Test Helpers
#if TOOLS
    internal void SetTuning(float minInterval, float maxInterval, float impulseMagnitude, float minSpeed)
    {
        _minInterval = minInterval;
        _maxInterval = maxInterval;
        _impulseMagnitude = impulseMagnitude;
        _minSpeed = minSpeed;
    }

    internal void SetWalkSpeedAttributeForTest(Attribute attribute) => _walkSpeedAttribute = attribute;
#endif
    #endregion
}

internal sealed class LateralJerkRuntime : MovementQuirkRuntime
{
    public float TimeUntilNextJerk;

    /// <summary>+1 or -1 — which side the next jerk goes to. Flips on every fire.</summary>
    public float Side;

    public IBlackboard? Blackboard;

    public LateralJerkRuntime(IRng rng) : base(rng) { }
}
