using System;
using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Status;
using Jmodot.Core.Visual.Effects;

namespace Jmodot.Implementation.Combat.Status;

using System.Collections.Generic;

public partial class DurationStatusRunner : StatusRunner, IDurationModifiable, IDurationRefreshable, IAmplifiable
{
    public float Duration { get; set; }
    public ICombatEffect? OnStartEffect { get; set; }
    public ICombatEffect? OnEndEffect { get; set; }

    private Timer _durationTimer;

    public void Setup(float duration,
        ICombatEffect? startEffect, ICombatEffect? endEffect,
        PackedScene? persistentVisuals, IEnumerable<CombatTag> tags,
        VisualEffect? visualEffect = null)
    {
        Duration = duration;
        OnStartEffect = startEffect;
        OnEndEffect = endEffect;
        PersistentVisuals = persistentVisuals;
        Tags = tags;
        StatusVisualEffect = visualEffect;
    }

    public override void _Ready()
    {
        _durationTimer = AcquireTimer("DurationTimer", oneShot: true, OnDurationExpired);
    }

    public override void Start(ICombatant target, HitContext context)
    {
        base.Start(target, context);

        if (OnStartEffect != null)
        {
            Target.ApplyEffect(OnStartEffect, Context);
        }

        // Setup Timer
        if (Duration > 0)
        {
            _durationTimer.WaitTime = Duration;
            _durationTimer.Start();
        }
        else
        {
            // > 0 is required for a duration effect.
            Stop();
        }
    }

    private void OnDurationExpired() => Stop();

    protected override void OnStop(bool wasDispelled)
    {
        if (OnEndEffect != null && Target != null)
        {
            Target.ApplyEffect(OnEndEffect, Context);
        }
    }

    #region IDurationModifiable Implementation

    /// <inheritdoc />
    public float RemainingDuration => (float)(_durationTimer?.TimeLeft ?? 0.0);

    /// <inheritdoc />
    public void ReduceDuration(float amount)
    {
        if (_durationTimer == null || _durationTimer.IsStopped())
        {
            return;
        }

        var newDuration = Math.Max(0f, (float)_durationTimer.TimeLeft - amount);
        SetDuration(newDuration);
    }

    /// <inheritdoc />
    public void ExtendDuration(float amount)
    {
        // A stopped timer is an endless status, which extending would cut down to a timed one.
        if (_durationTimer == null || _durationTimer.IsStopped())
        {
            return;
        }

        var newDuration = (float)_durationTimer.TimeLeft + amount;
        SetDuration(newDuration);
    }

    /// <inheritdoc />
    public void SetDuration(float newDuration)
    {
        if (_durationTimer == null)
        {
            return;
        }

        _durationTimer.Stop();

        if (newDuration <= 0)
        {
            Stop();
            return;
        }

        _durationTimer.WaitTime = newDuration;
        _durationTimer.Start();
    }

    #endregion

    #region IDurationRefreshable Implementation

    /// <inheritdoc />
    /// <remarks>
    /// The refresh is conditional even though <see cref="IDurationRefreshable"/> does not say so:
    /// only a <see cref="DurationStatusRunner"/> source carries a duration this runner can adopt.
    /// Any other shape leaves the current duration untouched — note this is narrower than
    /// <c>TickStatusRunner.RefreshDuration</c>, which also accepts a tick source.
    /// </remarks>
    public bool RefreshDuration(StatusRunner source)
    {
        if (source is DurationStatusRunner { Duration: > 0f } durationSource && _durationTimer?.IsStopped() == false)
        {
            SetDuration(durationSource.Duration);
            return true;
        }

        return false;
    }

    #endregion

    #region IAmplifiable Implementation

    /// <inheritdoc />
    public void Amplify(float magnitude)
    {
        // For duration runners, amplify means extend duration
        ExtendDuration(magnitude);
    }

    #endregion
}
