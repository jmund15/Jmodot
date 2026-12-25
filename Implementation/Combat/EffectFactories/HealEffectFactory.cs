namespace Jmodot.Implementation.Combat.EffectFactories;

using Core.Combat;
using Core.Combat.EffectDefinitions;
using Core.Shared.Attributes;
using Shared.GodotExceptions;
using Core.Stats;
using Effects;

/// <summary>
/// Factory that creates a HealEffect restoring a share of max health, a flat number of health points,
/// or both added together.
/// </summary>
[GlobalClass, Tool]
public partial class HealEffectFactory : CombatEffectFactory
{
    /// <summary>Share of the target's max health to restore; 0.1 is a tenth. Empty adds nothing.</summary>
    [Export]
    public BaseFloatValueDefinition? HealPercent { get; private set; }

    /// <summary>Health points to restore, whatever the target's max health is. Empty adds nothing.</summary>
    [Export]
    public BaseFloatValueDefinition? FlatAmount { get; private set; }

    public override ICombatEffect Create(IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        if (HealPercent == null && FlatAmount == null)
        {
            throw new ResourceConfigurationException(
                "HealEffectFactory needs HealPercent or FlatAmount; with neither it heals nothing.", this);
        }

        float percent = HealPercent?.ResolveFloatValue(stats) ?? 0f;
        float flat = FlatAmount?.ResolveFloatValue(stats) ?? 0f;
        return new HealEffect(percent, TargetVisualEffect, flat);
    }
}
