namespace Jmodot.Core.Combat;

using Stats;

/// <summary>
/// A factory whose effect can be undone, so a timed status can apply it and later take it back.
/// </summary>
[GlobalClass, Tool]
public abstract partial class RevertibleEffectFactory : CombatEffectFactory
{
    public sealed override ICombatEffect Create(IStatProvider? stats = null, EffectCreationSeed? seed = null)
        => CreateRevertible(stats, seed);

    /// <summary>Builds the effect in the form that can produce its own reverse.</summary>
    public abstract IRevertibleCombatEffect CreateRevertible(IStatProvider? stats = null, EffectCreationSeed? seed = null);
}
