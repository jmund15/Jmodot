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
public partial class DurationEffectFactory : CombatEffectFactory
{
    /// <summary>The status scene that sits on the target for the duration.</summary>
    [Export, RequiredExport] public PackedScene Runner { get; set; } = null!;
    /// <summary>Seconds the status lasts. 0 or less lasts until something removes it.</summary>
    [Export, RequiredExport] public BaseFloatValueDefinition Duration { get; set; } = new ConstantFloatDefinition(1.0f);
    /// <summary>Applied to the target once, as the status begins. Empty does nothing.</summary>
    [Export] public CombatEffectFactory? OnStartEffect { get; set; }
    /// <summary>Applied to the target once, as the status ends. Empty does nothing.</summary>
    [Export] public CombatEffectFactory? OnEndEffect { get; set; }
    /// <summary>What kind of status this is. Immunities and stacking rules read them.</summary>
    [Export] public GCol.Array<CombatTag> Tags { get; set; } = [];
    /// <summary>A scene shown on the target while the status lasts. Empty shows none.</summary>
    [Export] public PackedScene? PersistentVisuals { get; set; }
    /// <summary>Lets this status jump to others nearby. Empty never spreads.</summary>
    [Export] public StatusSpreadConfig? Spread { get; set; }

    public override ICombatEffect Create(Jmodot.Core.Stats.IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();

        var effect = new DurationEffect(
            Runner,
            Duration.ResolveFloatValue(stats),
            OnStartEffect?.Create(stats, seed),
            OnEndEffect?.Create(stats, seed),
            PersistentVisuals,
            Tags,
            TargetVisualEffect
        );
        effect.SpreadConfig = Spread;
        return effect;
    }
}
