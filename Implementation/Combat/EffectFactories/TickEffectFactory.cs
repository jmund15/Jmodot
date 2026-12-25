using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Status;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.Combat.Effects;
using Jmodot.Implementation.Combat.Status;
using GCol = Godot.Collections;

namespace Jmodot.Implementation.Combat.EffectFactories;

using Core.Combat.EffectDefinitions;
using Core.Stats;
using Core.Visual.Effects;
using Effects.StatusEffects;
using Shared;

[GlobalClass, Tool]
public partial class TickEffectFactory : CombatEffectFactory
{
    /// <summary>The status scene that sits on the target and fires the effect again and again.</summary>
    [Export, RequiredExport] public PackedScene Runner { get; set; } = null!;
    /// <summary>Seconds the status lasts. 0 or less lasts until something removes it.</summary>
    [Export, RequiredExport] public BaseFloatValueDefinition Duration { get; set; } = new ConstantFloatDefinition(1.0f);
    /// <summary>Seconds between ticks. Smaller ticks more often. 0 or less never ticks.</summary>
    [Export, RequiredExport] public BaseFloatValueDefinition Interval { get; set; } = new ConstantFloatDefinition(1.0f);
    /// <summary>Applied to the target on every tick, such as a little damage.</summary>
    [Export, RequiredExport] public CombatEffectFactory PerTickEffect { get; set; } = null!;
    /// <summary>What kind of status this is. Immunities and stacking rules read them.</summary>
    [Export] public GCol.Array<CombatTag> Tags { get; set; } = [];
    /// <summary>A scene shown on the target while the status lasts. Empty shows none.</summary>
    [Export] public PackedScene? PersistentVisuals { get; set; }
    // TODO: should this be a property of the 'PerTickEffect'?
    /// <summary>A scene played once as the status lands and again on each tick. Empty shows none.</summary>
    [Export] public PackedScene? TickVisuals { get; set; }
    /// <summary>Lets this status jump to others nearby. Empty never spreads.</summary>
    [Export] public StatusSpreadConfig? Spread { get; set; }

    public override ICombatEffect Create(IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();

        var effect = new TickEffect(
            Runner,
            Duration.ResolveFloatValue(stats),
            Interval.ResolveFloatValue(stats),
            PerTickEffect.Create(stats, seed),
            TickVisuals,
            PersistentVisuals,
            Tags,
            TargetVisualEffect
            );
        effect.SpreadConfig = Spread;
        return effect;
    }
}
