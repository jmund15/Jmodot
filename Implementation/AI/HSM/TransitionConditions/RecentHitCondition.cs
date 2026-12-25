namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using System;
using Core.AI;
using Core.AI.BB;
using Core.Combat;
using Core.Combat.Reactions;
using Godot;
using Implementation.AI.BB;
using Implementation.Shared;

/// <summary>
/// True when a CombatResult of the configured type and
/// magnitude occurred within the configured time window. Reads from CombatLog on
/// the BB; pairs with CombatLogger on the entity to populate the log.
/// <para>
/// Typical use is an attack step's Run While with Inverted=true, so any hit ends the attack. Threshold exports
/// (MinForce, MinDamage) make stability-style gating a pure data tweak.
/// </para>
/// <para>
/// A sustained result (<see cref="CombatResult.Sustained"/>) is not a hit here: a target standing in
/// a beam would otherwise abort every attack it starts.
/// </para>
/// </summary>
[GlobalClass, Tool]
public partial class RecentHitCondition : AICondition
{
    /// <summary>What counts as a hit. Damage counts only damage; Any also counts heals, statuses, stat changes and other effects that land.</summary>
    [ExportGroup("Filters")]
    [Export] public CombatResultType ResultType { get; set; } = CombatResultType.Damage;

    /// <summary>How many seconds of combat time back a hit still counts. Bigger remembers a hit longer; smaller sees only one that just landed.</summary>
    [Export(PropertyHint.Range, "0.01,10,0.01")]
    public float WindowSeconds { get; set; } = 0.1f;

    /// <summary>
    /// Minimum DamageResult.Force required to register as a hit. 0 = ignore force.
    /// Force is a DamageResult-only field; with ResultType=Any and MinForce>0,
    /// non-DamageResult events (Heal/Status/etc.) are excluded — set ResultType=Damage
    /// explicitly when gating on force to avoid the surprise.
    /// </summary>
    [Export(PropertyHint.Range, "0,1000,0.1")]
    public float MinForce { get; set; }

    /// <summary>
    /// Minimum DamageResult.FinalAmount required to register as a hit. 0 = ignore damage.
    /// Damage is a DamageResult-only field; same Any-vs-Damage interaction as MinForce.
    /// </summary>
    [Export(PropertyHint.Range, "0,1000,0.1")]
    public float MinDamage { get; set; }

    /// <summary>
    /// Flips the entire result. Set it on an attack step's Run While,
    /// so the attack goes on while there is no recent hit and fails on one.
    /// </summary>
    [ExportGroup("Gate")]
    [Export] public bool Inverted { get; set; }

    // Cached once per instance — closure captures `this` (a reference, not snapshotted values),
    // so the inner Matches* helpers read current [Export] field values each invocation. Inspector
    // mutations are picked up automatically with no cache-invalidation logic.
    private Func<CombatResult, bool>? _checkPredicate;

    public override string RowText
        => $"{(Inverted ? "No" : "A")} {(ResultType == CombatResultType.Any ? "combat" : ResultType.ToString().Capitalize().ToLowerInvariant())} result in the last {RowWords.Number(WindowSeconds)} s"
        + (MinForce > 0f ? $", force {RowWords.Number(MinForce)} or more" : "")
        + (MinDamage > 0f ? $", damage {RowWords.Number(MinDamage)} or more" : "");

    public override bool Check(Node agent, IBlackboard bb)
    {
        if (!bb.TryGet(BBDataSig.CombatLog, out CombatLog? log) || log == null)
        {
            // No log on BB → no hits could have been recorded.
            // Honour Inverted so a missing CombatLogger doesn't permanently lock down
            // any task that's gated as "abort if recent hit" via Inverted=true.
            return Inverted;
        }

        _checkPredicate ??= r => !r.Sustained && MatchesType(r) && MatchesForce(r) && MatchesDamage(r);
        var hit = log.AnyWithinCombatTime<CombatResult>(WindowSeconds, _checkPredicate);

        return Inverted ? !hit : hit;
    }

    private bool MatchesType(CombatResult r) => ResultType switch
    {
        CombatResultType.Any => r is not ImpactReport,
        CombatResultType.Damage => r is DamageResult,
        CombatResultType.Heal => r is HealResult,
        CombatResultType.Status => r is StatusResult,
        CombatResultType.StatusExpired => r is StatusExpiredResult,
        CombatResultType.Stat => r is StatResult,
        CombatResultType.Effect => r is EffectResult,
        _ => false,
    };

    private bool MatchesForce(CombatResult r) =>
        MinForce <= 0f || (r is IForceCarrier c && c.Force >= MinForce);

    private bool MatchesDamage(CombatResult r) =>
        MinDamage <= 0f || (r is DamageResult d && d.FinalAmount >= MinDamage);
}
