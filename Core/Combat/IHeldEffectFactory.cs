namespace Jmodot.Core.Combat;

using Jmodot.Core.Stats;

/// <summary>
/// An effect factory whose effect can be held: applied with no duration, it lasts until whoever applied it
/// cancels the runner in the result. The capability a standing effect needs.
/// </summary>
public interface IHeldEffectFactory
{
    /// <summary>
    /// The held form of the factory's effect. It ignores any authored duration and never spreads, because a
    /// spread copy would have no holder to end it.
    /// </summary>
    ICombatEffect CreateHeld(IStatProvider? stats = null, EffectCreationSeed? seed = null);
}
