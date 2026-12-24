namespace Jmodot.Core.Combat;

using Jmodot.Core.Stats;

/// <summary>
/// An effect factory whose effect can be endless: applied with no duration, it lasts until whoever applied it
/// cancels the runner in the result. The capability a standing effect needs.
/// </summary>
public interface IEndlessEffectFactory
{
    /// <summary>
    /// The endless form of the factory's effect. It ignores any authored duration and never spreads, because a
    /// spread copy would have no owner to end it.
    /// </summary>
    ICombatEffect CreateEndless(IStatProvider? stats = null, EffectCreationSeed? seed = null);
}
