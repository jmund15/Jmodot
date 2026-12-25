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
using Shared;

[GlobalClass, Tool]
public partial class DurationRevertibleEffectFactory : CombatEffectFactory
{
    /// <summary>The status scene that sits on the target and undoes the change when it ends.</summary>
    [Export, RequiredExport] public PackedScene Runner { get; set; } = null!;
    /// <summary>Seconds the change lasts before it is undone. 0 or less lasts until something removes it.</summary>
    [Export, RequiredExport] public BaseFloatValueDefinition Duration { get; set; } = null!;
    /// <summary>The effect applied for the duration and undone when it ends.</summary>
    [Export, RequiredExport] public RevertibleEffectFactory RevertibleEffect { get; set; } = null!;
    [Export] public GCol.Array<CombatTag> Tags { get; set; } = [];
    [Export] public PackedScene? PersistentVisuals { get; set; }
    [Export] public StatusSpreadConfig? Spread { get; set; }

    public override ICombatEffect Create(Jmodot.Core.Stats.IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();

        var revertEffect = new DurationRevertEffect(
            Runner,
            Duration.ResolveFloatValue(stats),
            RevertibleEffect.CreateRevertible(stats, seed),
            PersistentVisuals,
            Tags,
            TargetVisualEffect
        );
        revertEffect.SpreadConfig = Spread;
        return revertEffect;
    }
}
