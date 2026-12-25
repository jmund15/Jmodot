using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Status;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.Combat.Effects;
using Jmodot.Implementation.Combat.Status;
using GCol = Godot.Collections;

namespace Jmodot.Implementation.Combat.EffectFactories;

using Core.Combat.EffectDefinitions;
using Effects.StatusEffects;

[GlobalClass, Tool]
public partial class DelayedEffectFactory : CombatEffectFactory
{
    /// <summary>The status scene that counts down on the target and then applies the effect.</summary>
    [Export, RequiredExport] public PackedScene Runner { get; set; } = null!;
    /// <summary>Seconds from the hit until the effect lands.</summary>
    [Export, RequiredExport] public BaseFloatValueDefinition Delay { get; set; } = new ConstantFloatDefinition(1.0f);
    /// <summary>What happens to the target when the countdown ends.</summary>
    [Export, RequiredExport] public CombatEffectFactory EffectToApply { get; set; } = null!;
    /// <summary>What kind of status this is. Immunities and stacking rules read them.</summary>
    [Export] public GCol.Array<CombatTag> Tags { get; set; } = [];
    /// <summary>A scene shown on the target while the countdown runs. Empty shows none.</summary>
    [Export] public PackedScene? PersistentVisuals { get; set; }
    /// <summary>Lets this status jump to others nearby. Empty never spreads.</summary>
    [Export] public StatusSpreadConfig? Spread { get; set; }

    public override ICombatEffect Create(Jmodot.Core.Stats.IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();

        var effect = new DelayEffect(
            Runner,
            Delay.ResolveFloatValue(stats),
            EffectToApply.Create(stats, seed),
            PersistentVisuals,
            Tags,
            TargetVisualEffect
        );
        effect.SpreadConfig = Spread;
        return effect;
    }
}
