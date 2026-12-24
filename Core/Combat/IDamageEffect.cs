namespace Jmodot.Core.Combat;

/// <summary>
/// A combat effect that takes health. A reaction reads it as the hit's damage, and a reaction that
/// replaces the damage removes every effect that carries this.
/// </summary>
public interface IDamageEffect : ICombatEffect
{
    /// <summary>The damage this effect asks of this hit: after spatial falloff, before the receiver's
    /// own scaling. A crit still deferred to apply time is not included.</summary>
    float DamageFor(in HitContext context);
}
