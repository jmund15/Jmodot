using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Status;
using Jmodot.Core.Visual.Effects;

namespace Jmodot.Implementation.Combat.Status;

using System.Collections.Generic;

public partial class DurationRevertibleStatusRunner : StatusRunner, IDurationRefreshable
{
    public float Duration { get; private set; }
    public IRevertibleCombatEffect RevertibleEffect { get; private set; } = null!;

    private Timer _durationTimer = null!;

    public void Setup(float duration, IRevertibleCombatEffect revertibleEffect,
        PackedScene? persistentVisuals, IEnumerable<CombatTag> tags,
        VisualEffect? visualEffect = null)
    {
        Duration = duration;
        RevertibleEffect = revertibleEffect.CreateApplication();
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

        // Apply Start Effect
        Target.ApplyEffect(RevertibleEffect!, Context);

        // Setup Timer
        if (Duration > 0)
        {
            // TODO: see if scene tree timer oneshot is superior to new Timer Node.
            //GetTree().CreateTimer(Duration).Timeout += () => Stop();

            _durationTimer.WaitTime = Duration;
            _durationTimer.Start();
        }
        else
        {
            // Instant finish if 0 duration? Or maybe infinite?
            // Assuming 0 means instant for now, or infinite if negative?
            // Let's assume > 0 is required for a duration effect.
            Stop();
        }
    }

    private void OnDurationExpired() => Stop();

    /// <summary>Restarts the timer with the incoming duration; the applied effect is left in place.</summary>
    public bool RefreshDuration(StatusRunner source)
    {
        // A stopped timer is an endless status, which a timed dose never shortens.
        if (source is not DurationRevertibleStatusRunner { Duration: > 0f } incoming || _durationTimer.IsStopped()) { return false; }

        _durationTimer.WaitTime = incoming.Duration;
        _durationTimer.Start();
        return true;
    }

    protected override void OnStop(bool wasDispelled)
    {
        if (Target == null) { return; }

        // Revert effect (null-guard: GetRevertEffect returns null when stat wasn't applied)
        var revertEffect = RevertibleEffect.GetRevertEffect(Target, Context);
        if (revertEffect != null)
        {
            Target.ApplyEffect(revertEffect, Context);
        }
    }
}
