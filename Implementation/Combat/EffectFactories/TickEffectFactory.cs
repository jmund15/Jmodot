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
public partial class TickEffectFactory : CombatEffectFactory, IHeldEffectFactory
{
    [Export, RequiredExport] public PackedScene Runner { get; set; } = null!;
    [Export] public BaseFloatValueDefinition Duration { get; set; } = new ConstantFloatDefinition(1.0f);
    [Export] public BaseFloatValueDefinition Interval { get; set; } = new ConstantFloatDefinition(1.0f);
    [Export, RequiredExport] public CombatEffectFactory PerTickEffect { get; set; } = null!;
    [Export] public GCol.Array<CombatTag> Tags { get; set; } = [];
    [Export] public PackedScene? PersistentVisuals { get; set; }
    // TODO: should this be a property of the 'PerTickEffect'?
    [Export] public PackedScene? TickVisuals { get; set; }
    [Export] public VisualEffect? TickVisualEffect { get; set; }
    [Export] public StatusSpreadConfig? Spread { get; set; }

    public override ICombatEffect Create(IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();

        var effect = Build(Duration.ResolveFloatValue(stats), stats, seed);
        effect.SpreadConfig = Spread;
        return effect;
    }

    /// <inheritdoc />
    public ICombatEffect CreateHeld(IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();

        return Build(0f, stats, seed);
    }

    private TickEffect Build(float duration, IStatProvider? stats, EffectCreationSeed? seed)
        => new(
            Runner,
            duration,
            Interval.ResolveFloatValue(stats),
            PerTickEffect.Create(stats, seed),
            TickVisuals,
            PersistentVisuals,
            Tags,
            TargetVisualEffect,
            TickVisualEffect);
}
