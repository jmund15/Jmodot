namespace Jmodot.Core.Combat;

using EffectDefinitions;
using Jmodot.Core.Visual.Effects;
using Stats;

/// <summary>
/// Base class for Combat Effect Creation.
/// Desiging the factory/create pattern allows for resource to be stateless
/// while maintaining resource/exportability in the Godot editor
/// </summary>
[GlobalClass, Tool]
public abstract partial class CombatEffectFactory : Resource, ICombatEffectFactory
{
    /// <summary>Shown on the target while this effect acts: once for an instant effect, for the status's life for a status.</summary>
    [Export] public VisualEffect? TargetVisualEffect { get; set; }

    public abstract ICombatEffect Create(Jmodot.Core.Stats.IStatProvider? stats = null, EffectCreationSeed? seed = null);
}
