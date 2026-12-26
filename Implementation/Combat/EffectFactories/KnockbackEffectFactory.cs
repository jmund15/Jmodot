namespace Jmodot.Implementation.Combat.EffectFactories;

using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.EffectDefinitions;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Core.Stats;
using Jmodot.Implementation.Combat.Effects;

/// <summary>
/// Gives out the <see cref="KnockbackEffect"/> a designer authored on it. A push with a fixed strength is shared by
/// every caller, since applying it changes nothing on it. One whose strength reads stats comes out as a copy that
/// holds the strength those stats gave.
/// </summary>
[GlobalClass, Tool]
public partial class KnockbackEffectFactory : CombatEffectFactory
{
    /// <summary>The push this gives the target: its strength, direction and falloff.</summary>
    [Export, RequiredExport] private KnockbackEffect _effect = null!;

    public override ICombatEffect Create(IStatProvider? stats = null, EffectCreationSeed? seed = null)
    {
        this.ValidateRequiredExports();
        if (this._effect.BaseForce is null or ConstantFloatDefinition)
        {
            return this._effect;
        }

        var made = (KnockbackEffect)this._effect.Duplicate();
        made.BaseForce = new ConstantFloatDefinition(this._effect.BaseForce.ResolveFloatValue(stats));
        return made;
    }

#if TOOLS
    internal void SetEffectForTesting(KnockbackEffect effect) => this._effect = effect;
#endif
}
