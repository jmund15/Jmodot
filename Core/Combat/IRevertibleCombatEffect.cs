namespace Jmodot.Core.Combat;

using System;
using Reactions;

public interface IRevertibleCombatEffect : ICombatEffect
{
    /// <summary>
    /// Returns a copy of this effect that has not been applied yet. One effect instance is shared by
    /// every hit of a spell, so whatever will revert an application must apply its own copy.
    /// </summary>
    IRevertibleCombatEffect CreateApplication();

    /// <summary>
    /// The effect that undoes what this instance applied, or null when it applied nothing.
    /// </summary>
    ICombatEffect? GetRevertEffect(ICombatant target, HitContext context);
}
