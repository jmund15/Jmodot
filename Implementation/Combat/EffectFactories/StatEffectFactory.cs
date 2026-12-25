using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.Combat.Effects;

namespace Jmodot.Implementation.Combat.EffectFactories;

using System;
using Core.Stats;
using Shared;
using GCol = Godot.Collections;

[GlobalClass, Tool]
public partial class StatEffectFactory : RevertibleEffectFactory
{
    /// <summary>Which stat of the target changes, and by how much.</summary>
    [Export, RequiredExport] public StatModifier Modification { get; set; } = null!;
    /// <summary>What kind of change this is. Reactions and immunities read them.</summary>
    [Export] public GCol.Array<CombatTag> Tags { get; set; } = [];
    public override IRevertibleCombatEffect CreateRevertible(IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();
        return new StatEffect(Modification.Attribute, Modification.Modifier, Tags, TargetVisualEffect);
    }
}
