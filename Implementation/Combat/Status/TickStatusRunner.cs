using System;
using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Status;
using Jmodot.Core.Math;
using Jmodot.Core.Visual.Effects;
using Jmodot.Implementation.Shared;

namespace Jmodot.Implementation.Combat.Status;

using System.Collections.Generic;

public partial class TickStatusRunner : StatusRunner, IDurationModifiable, IDurationRefreshable, IAmplifiable, IHoldable
{
    public float Duration { get; private set; }
    public float Interval { get; private set; }
    public ICombatEffect TickEffect { get; private set; }

    /// <summary>
    /// Optional visual scene to spawn on each tick.
    /// </summary>
    public PackedScene? TickVisuals { get; set; }

    private IntervalClock _tickClock;
    private Timer _durationTimer;
    private bool _isHeld;

    // Captured once at Start: the entry hit's Source is a pooled spell body, so re-reading it on
    // every tick can resolve a different spell's identity once the body is recycled.
    private float _tickMagnitudeScale = 1f;

    private bool IsEndless => !(Duration > 0f);

    public void Setup(float duration, float interval, ICombatEffect tickEffect, PackedScene? tickVisuals,
        PackedScene? persistentVisuals, IEnumerable<CombatTag> tags,
        VisualEffect? visualEffect = null)
    {
        Duration = duration;
        Interval = interval;
        TickEffect = tickEffect;
        TickVisuals = tickVisuals;
        PersistentVisuals = persistentVisuals;
        Tags = tags;
        StatusVisualEffect = visualEffect;
    }
    public override void _Ready()
    {
        _durationTimer = AcquireTimer("DurationTimer", oneShot: true);
        SetPhysicsProcess(false);
    }

    public override void Start(ICombatant target, HitContext context)
    {
        base.Start(target, context);

        // Resolved once from the entry hit's source identity (the spell body, not the caster);
        // every tick reuses it, so the status scales by what inflicted it.
        _tickMagnitudeScale = IncomingMagnitude.Resolve(context.Source ?? context.Attacker, target);

        // Duration <= 0 means "infinite" — tick timer runs until manually stopped
        // (by cleanse, death, etc). The duration timer simply doesn't start.

        // Setup Duration Timer
        if (Duration > 0)
        {
            _durationTimer.WaitTime = Duration;
            _durationTimer.Timeout += OnDurationExpired;
            _durationTimer.Start();
        }

        // Setup Tick Clock
        if (Interval > 0)
        {
            _tickClock = new IntervalClock(Interval);
            SetPhysicsProcess(true);
        }

        // Fire the per-tick *visual* once at application time so the moment of
        // status onset is legible to the player. Damage application stays on the
        // Interval timer to preserve DPS — only the visual portion runs eagerly.
        PlayTickVisuals();
    }

    public override void _PhysicsProcess(double delta)
    {
        // A Stop inside OnTick (target died, cleansed) turns processing off; the remaining due fires drop.
        for (int due = _tickClock.Advance(delta); due > 0 && IsPhysicsProcessing(); due--)
        {
            OnTick();
        }
    }

    private void PlayTickVisuals()
    {
        // The per-tick effect owns its flash: its Visual is its TargetVisualEffect.
        var tickFlash = TickEffect?.Visual;
        if (tickFlash != null)
        {
            VisualController?.PlayEffect(tickFlash);
        }

        if (TickVisuals != null)
        {
            var visual = TickVisuals.Instantiate();
            if (visual is not Node3D)
            {
                Shared.JmoLogger.Warning(this, $"TickVisuals instantiated as {visual.GetType().Name}, expected Node3D");
            }
            Target.OwnerNode.AddChild(visual);
        }
    }

    private void OnTick()
    {
        PlayTickVisuals();

        if (TickEffect != null)
        {
            // Reissue the original impact context as Tick-kind so the per-tick visual
            // (e.g. burn-tint flash) isn't stacked with the generic damage hit-flash —
            // HitFlashComponent and similar primary-impact-only subscribers filter on Kind.
            TickEffect.Apply(Target, Context.WithKind(Jmodot.Core.Health.DamageKind.Tick),
                _tickMagnitudeScale);
        }
    }

    private void OnDurationExpired() => Stop();

    public override void Stop(bool wasDispelled = false)
    {
        // Timers are nullable until _Ready fires. Defensive guards against pre-Ready Stop
        // (factory rejection cleanup, externally-driven dispel before AddChild completes).
        SetPhysicsProcess(false);
        if (_durationTimer != null)
        {
            _durationTimer.Timeout -= OnDurationExpired;
            _durationTimer.Stop();
        }
        base.Stop(wasDispelled);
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
        if (_durationTimer == null || IsEndless)
        {
            return;
        }

        var newDuration = (float)_durationTimer.TimeLeft + amount;
        SetDuration(newDuration);
    }

    /// <inheritdoc />
    /// <remarks>An endless runner (no positive authored Duration) has no timer to set and ignores this.</remarks>
    public void SetDuration(float newDuration)
    {
        if (_durationTimer == null || IsEndless)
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
    /// <para>Virtual so subclasses can rescale the refreshed duration (the incoming runner has
    /// never started, so its Duration carries no target-side scaling).</para>
    /// <para>
    /// OVERRIDE CONTRACT: the refresh is conditional even though <see cref="IDurationRefreshable"/>
    /// does not say so — only a source that carries a duration concept may drive
    /// <see cref="SetDuration"/>. An override MUST route through
    /// <see cref="TryGetSourceDuration"/> (or reproduce it exactly) and MUST leave the current
    /// duration untouched when it returns false; silently extending on an unhandled source shape
    /// is a behavior change, not a rescale. Overrides are expected to transform the resolved
    /// duration, not to change which sources are honored.
    /// </para>
    /// </remarks>
    public virtual void RefreshDuration(StatusRunner source)
    {
        if (TryGetSourceDuration(source, out var duration))
        {
            SetDuration(duration);
        }
        else
        {
            // The incoming runner is never adopted (AddStatus reports false), so an unhandled
            // shape drops the incoming status.
            JmoLogger.Warning(this, $"[Status] RefreshDuration ignored source without a duration concept: {source?.GetType().Name ?? "null"}");
        }
    }

    /// <summary>
    /// Resolves the duration carried by a refresh source. Returns false when the source carries
    /// no duration (an endless tick source included) — callers, including <see cref="RefreshDuration"/> overrides, must then
    /// leave the current duration untouched.
    /// </summary>
    protected static bool TryGetSourceDuration(StatusRunner source, out float duration)
    {
        if (source is TickStatusRunner tickSource)
        {
            duration = tickSource.Duration;
            return !tickSource.IsEndless;
        }

        if (source is DurationStatusRunner durationSource)
        {
            duration = durationSource.Duration;
            return true;
        }

        duration = 0f;
        return false;
    }

    #endregion

    #region IHoldable Implementation

    /// <inheritdoc />
    public bool IsHeld => _isHeld;

    /// <inheritdoc />
    /// <remarks>
    /// Pauses the duration timer and the tick clock together, so a held poison keeps its remaining
    /// time and its tick phase. The clock keeps its remainder; release resumes it where it stopped.
    /// </remarks>
    public void SetHeld(bool held)
    {
        _isHeld = held;
        if (_durationTimer != null)
        {
            _durationTimer.Paused = held;
        }

        SetPhysicsProcess(!held && Interval > 0);
    }

    #endregion

    #region IAmplifiable Implementation

    /// <inheritdoc />
    public void Amplify(float magnitude)
    {
        // For tick runners, amplify means extend duration (more ticks)
        ExtendDuration(magnitude);
    }

    #endregion
}
