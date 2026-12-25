namespace Jmodot.Implementation.Combat.EffectFactories;

using Core.Combat;
using Core.Combat.EffectDefinitions;
using Core.Shared.Attributes;
using Core.Stats;
using Effects;

/// <summary>
/// Factory that creates a HealEffect restoring a percentage of max health.
/// Used by TickEffectFactory for health-over-time (regen) player effects.
/// </summary>
[GlobalClass, Tool]
public partial class HealEffectFactory : CombatEffectFactory
{
    /// <summary>Share of the target's maximum health restored: 0.25 is a quarter.</summary>
    [Export, RequiredExport]
    public BaseFloatValueDefinition HealPercent { get; private set; } = null!;

    public override ICombatEffect Create(IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();

        float percent = HealPercent.ResolveFloatValue(stats);
        return new HealEffect(percent, TargetVisualEffect);
    }
}
