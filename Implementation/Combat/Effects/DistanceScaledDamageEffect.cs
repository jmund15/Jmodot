using System.Linq;
using Godot;
using Jmodot.Core.Combat;
using Jmodot.Implementation.Combat;
using Jmodot.Implementation.Health;
using Jmodot.Implementation.AI.BB;
using Jmodot.Core.Visual.Effects;

namespace Jmodot.Implementation.Combat.Effects;

using System.Collections.Generic;
using Core.Combat.EffectDefinitions;
using Core.Combat.Reactions;
using Shared;

/// <summary>
/// A damage effect that scales damage and knockback based on distance from the epicenter.
/// Closer targets take more damage/knockback; farther targets take less.
/// </summary>
public struct DistanceScaledDamageEffect : IDamageEffect
{
    public float BaseDamage { get; }
    public float BaseKnockback { get; }
    public readonly bool IsCritical;
    public readonly float KnockbackVelocityScaling;
    public readonly CritResolution Mode;
    public readonly float CritChance;
    public readonly float CritMultiplier;
    public readonly int CritEffectIndex;
    public IEnumerable<CombatTag> Tags { get; private set; }
    public VisualEffect? Visual { get; private init; }

    private readonly DistanceFalloffConfig? _damageFalloff;
    private readonly DistanceFalloffConfig? _knockbackFalloff;

    public DistanceScaledDamageEffect(
        float baseDamage,
        float baseKnockback,
        IEnumerable<CombatTag> tags,
        bool isCritical,
        DistanceFalloffConfig? damageFalloff,
        DistanceFalloffConfig? knockbackFalloff,
        float knockbackVelocityScaling = 1f,
        VisualEffect? visual = null,
        CritResolution mode = CritResolution.Resolved,
        float critChance = 0f,
        float critMultiplier = 1f,
        int critEffectIndex = 0)
    {
        BaseDamage = baseDamage;
        BaseKnockback = baseKnockback;
        Tags = tags ?? [];
        IsCritical = isCritical;
        _damageFalloff = damageFalloff;
        _knockbackFalloff = knockbackFalloff;
        KnockbackVelocityScaling = knockbackVelocityScaling;
        Visual = visual;
        Mode = mode;
        CritChance = critChance;
        CritMultiplier = critMultiplier;
        CritEffectIndex = critEffectIndex;
    }

    public float DamageFor(in HitContext context)
    {
        if (_damageFalloff == null) { return BaseDamage; }

        return _damageFalloff.ShouldAffect(context.DistanceFromEpicenter)
            ? BaseDamage * _damageFalloff.GetMultiplier(context.DistanceFromEpicenter)
            : 0f;
    }

    public IDamageEffect Rescaled(float damageScale, float knockbackScale) => new DistanceScaledDamageEffect(
        BaseDamage * damageScale,
        BaseKnockback * knockbackScale,
        Tags,
        IsCritical,
        _damageFalloff,
        _knockbackFalloff,
        KnockbackVelocityScaling,
        Visual,
        Mode,
        CritChance,
        CritMultiplier,
        CritEffectIndex);

    public CombatResult? Apply(ICombatant target, HitContext context, float incomingMagnitudeScale = 1.0f)
    {
        // 1. Check if we should affect this target at all
        if (_damageFalloff != null && !_damageFalloff.ShouldAffect(context.DistanceFromEpicenter))
        {
            return null;
        }

        // 2. Calculate distance-based multipliers
        float knockbackMultiplier = _knockbackFalloff?.GetMultiplier(context.DistanceFromEpicenter) ?? 1f;

        float finalDamage = DamageFor(context);

        // Resolved: crit baked into BaseDamage at the factory. DeferredPerHit: roll now from this hit's
        // lineage seed and apply the multiplier after distance scaling (product is commutative with the
        // Resolved order, so the final number matches base*crit*distance either way).
        bool isCritical = IsCritical;
        if (Mode == CritResolution.DeferredPerHit)
        {
            isCritical = RollDeferredCrit(context);
            if (isCritical) { finalDamage *= CritMultiplier; }
        }

        float scaledBaseKnockback = BaseKnockback * knockbackMultiplier;

        // 3. Add velocity-based knockback
        float impactSpeed = context.ImpactVelocity.Length();
        float totalKnockback = scaledBaseKnockback + (impactSpeed * KnockbackVelocityScaling);

        // 4. Apply damage
        if (!target.Blackboard.TryGet<HealthComponent>(BBDataSig.HealthComponent, out var health))
        {
            JmoLogger.Error(this, $"Target '{target.GetUnderlyingNode().Name}' has no HealthComponent!");
            return null;
        }

        if (health == null)
        {
            JmoLogger.Error(this, $"Target '{target.GetUnderlyingNode().Name}' HealthComponent resolved to null!");
            return null;
        }

        float dealtDamage = IncomingMagnitude.ApplyDamage(health, finalDamage, incomingMagnitudeScale, context, Tags?.ToArray());

        // 5. Return result
        return new DamageResult
        {
            Source = context.Source,
            Target = target.OwnerNode,
            Tags = Tags,
            OriginalAmount = BaseDamage,
            FinalAmount = dealtDamage,
            Direction = context.HitDirection,
            Force = totalKnockback,
            IsCritical = isCritical,
            IsFatal = health.IsDead
        };
    }

    private bool RollDeferredCrit(HitContext context)
    {
        // Null HitSeed → UnseededByDesign (graceful, silent; the hurtbox already warned at ResolveHitSeed).
        // Never NonDeterministic (the migration-debt marker). Mirrors DamageEffect.RollDeferredCrit.
        float roll = context.HitSeed.HasValue
            ? new JmoRng(SeedManager.DeriveChild(context.HitSeed.Value, SeedKinds.Crit, CritEffectIndex)).GetRndFloat()
            : JmoRng.UnseededByDesign().GetRndFloat();
        return CritResolver.Resolve(roll, CritChance);
    }
}
