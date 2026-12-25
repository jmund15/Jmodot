namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.Combat.Reactions;
using Godot;
using Jmodot.Core.Combat;
using Jmodot.Implementation.Combat;
using Jmodot.Core.AI.BB;
using Jmodot.Implementation.AI.BB;

/// <summary>
/// A flexible condition for selecting reaction states based on force-bearing combat events.
/// Matches a <see cref="DamageResult"/> (a hit that both damages and knocks back) by its force, and a
/// <see cref="KnockbackAppliedResult"/> (the push a receiver actually applied, such as a Wind-Blast
/// that delivers impulse without damage) by its velocity change.
/// Enables data-driven reaction tiers (flinch/hurt/launch/crumple) via .tres configuration.
/// A sustained result (<see cref="CombatResult.Sustained"/>) never matches: a held contact's push is
/// not a blow, and re-entering a reaction tier every tick would lock its target in it.
///
/// Example configurations:
/// - Flinch: MinForce=0, MaxForce=15
/// - Launch: MinForce=30, MaxForce=∞
/// - Crumple (high-damage low-knockback hit): pair with DamageCondition's MinDamage/MaxDamage
///
/// MinForce and MaxForce compare the receiver's post-resistance velocity change (m/s) for a
/// KnockbackAppliedResult, and the effect's pre-resistance amplitude for a DamageResult: different
/// physical meanings, so tune thresholds for the result type your hits produce. A producer's own
/// KnockbackResult never matches; only what a receiver applied does.
/// </summary>
[GlobalClass, Tool]
public partial class KnockbackCondition : CombatLogCondition
{
    /// <summary>
    /// Minimum knockback force required to trigger this condition.
    /// </summary>
    [Export] public float MinForce { get; set; } = 0f;

    /// <summary>
    /// Maximum knockback force allowed for this condition.
    /// Use float.MaxValue (or a very high number in editor) for no upper limit.
    /// </summary>
    [Export] public float MaxForce { get; set; } = float.MaxValue;

    /// <summary>
    /// Optional tags that must be present on the damage result.
    /// If empty, no tag filtering is applied.
    /// </summary>
    [Export] public Godot.Collections.Array<CombatTag> RequiredTags { get; set; } = [];

    /// <summary>
    /// Evidence window in combat-time seconds. 0 (default) = the current physics tick, widened by the receiver's own
    /// push evidence while its push is landing. Set &gt; 0 when this condition is ANDed with a persistent physics
    /// observation (e.g. VerticalVelocityCondition) and the event must stay visible for longer.
    /// </summary>
    [Export(PropertyHint.Range, "0.0,2.0,0.05,suffix:s")]
    public float WithinSeconds { get; set; }

    /// <summary>
    /// On (default): defers this transition while the victim's own push is pending (held, or queued and not yet
    /// applied by its movement), so a launch-strength hit cannot match a lower tier first, and after it lands reads
    /// the receiver's push evidence in place of Within Seconds. Off: Within Seconds alone decides, and the
    /// transition can fire while the push is pending.
    /// </summary>
    [Export] public bool DeferWhilePushPending { get; set; } = true;

    public override string RowText
        => $"Knockback {RowWords.Band(MinForce, MaxForce) ?? "of any force"}{TagWords(RequiredTags)}";

    protected override bool CheckEvent(CombatLog log, IBlackboard bb)
    {
        // Damaging hits route through DamageResult (Fireball, Slap), pushes through the receiver's
        // KnockbackAppliedResult (Wind Blast), logged post-resistance, so launch thresholds match
        // what the actor actually experienced.
        var push = KnockbackComponent3D.GetPushEvidence(bb);
        if (DeferWhilePushPending && push.Pending) { return false; }
        float window = Mathf.Max(WithinSeconds, push.Seconds);
        return Matches<DamageResult>(log, r => r.Force, window) || Matches<KnockbackAppliedResult>(log, r => r.DeltaV, window);
    }

    private bool Matches<T>(CombatLog log, System.Func<T, float> amount, float window) where T : CombatResult
    {
        bool MatchesEntry(T r)
        {
            if (r.Sustained) { return false; }

            var value = amount(r);
            if (value < MinForce || value > MaxForce)
            {
                return false;
            }

            return CombatTagMatcher.MatchesTags(r.Tags, RequiredTags, TagMatchMode.Any);
        }

        return log.AnyWithinCombatTime<T>(window, MatchesEntry);
    }
}
