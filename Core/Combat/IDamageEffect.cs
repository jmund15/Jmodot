namespace Jmodot.Core.Combat;

using System.Collections.Generic;

/// <summary>
/// A combat effect that takes health. Code that asks how hard a payload hits, or rebuilds its damage,
/// goes through this contract and never through one concrete class.
/// </summary>
public interface IDamageEffect : ICombatEffect
{
    /// <summary>The damage before any hit exists: no spatial falloff, no receiver scaling. A crit still
    /// deferred to apply time is not included.</summary>
    float BaseDamage { get; }

    /// <summary>The knockback before any hit exists: no falloff, no impact speed.</summary>
    float BaseKnockback { get; }

    /// <summary>The damage this effect asks of this hit: after spatial falloff, before the receiver's
    /// own scaling. A crit still deferred to apply time is not included.</summary>
    float DamageFor(in HitContext context);

    /// <summary>A copy that differs only in its damage and knockback, each multiplied by its scale.</summary>
    IDamageEffect Rescaled(float damageScale, float knockbackScale);
}

/// <summary>The one way to total a payload's damage: every <see cref="IDamageEffect"/> counts.</summary>
public static class DamageEffectTotals
{
    /// <summary>Summed base damage and knockback; false when nothing here takes health.</summary>
    public static bool TryGetBaseDamage(this IEnumerable<ICombatEffect>? effects, out float damage, out float knockback)
    {
        damage = 0f;
        knockback = 0f;
        if (effects == null) { return false; }

        bool found = false;
        foreach (var effect in effects)
        {
            if (effect is not IDamageEffect taken) { continue; }
            damage += taken.BaseDamage;
            knockback += taken.BaseKnockback;
            found = true;
        }
        return found;
    }

    /// <summary>Summed damage asked of this hit; 0 when nothing here takes health.</summary>
    public static float DamageFor(this IEnumerable<ICombatEffect> effects, in HitContext context)
    {
        float damage = 0f;
        foreach (var effect in effects)
        {
            if (effect is IDamageEffect taken) { damage += taken.DamageFor(context); }
        }
        return damage;
    }
}
