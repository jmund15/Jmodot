using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Visual.Effects;

namespace Jmodot.Implementation.Combat.Status;

using System.Collections.Generic;

public partial class DelayedStatusRunner : StatusRunner
{
    public float Delay { get; set; }
    public ICombatEffect Effect { get; set; } = null!;

    private Timer _delayTimer = null!;

    public void Setup(float delay,
        ICombatEffect effect,
        PackedScene? persistentVisuals, IEnumerable<CombatTag> tags,
        VisualEffect? visualEffect = null)
    {
        Delay = delay;
        Effect = effect;
        PersistentVisuals = persistentVisuals;
        Tags = tags;
        StatusVisualEffect = visualEffect;
    }

    public override void _Ready()
    {
        _delayTimer = AcquireTimer("DelayTimer", oneShot: true, OnDelayFinished);
    }

    public override void Start(ICombatant target, HitContext context)
    {
        base.Start(target, context);

        if (Delay > 0)
        {
            _delayTimer.WaitTime = Delay;
            _delayTimer.Start();
        }
        else
        {
            OnDelayFinished();
        }
    }

    private void OnDelayFinished()
    {
        Target.ApplyEffect(Effect, Context);
        Stop();
    }
}
