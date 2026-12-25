namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Jmodot.Core.AI.BB;
using Core.Combat.Reactions;
using Godot;
using Jmodot.Core.Combat;

/// <summary>
/// Passes on a damage result in the current frame's combat log within the damage range and carrying a
/// required tag. A sustained result (<see cref="CombatResult.Sustained"/>) never passes: this is a
/// per-blow reaction, and a held contact re-entering it every tick would lock its target in place.
/// </summary>
[GlobalClass, Tool]
public partial class DamageCondition : CombatLogCondition
{
    /// <summary>
    /// Minimum damage amount (FinalAmount) required to trigger this condition.
    /// </summary>
    [Export] public float MinDamage { get; set; } = 0f;

    /// <summary>
    /// Maximum damage amount (FinalAmount) allowed for this condition.
    /// Use a very high number for no upper limit.
    /// </summary>
    [Export] public float MaxDamage { get; set; } = 1000f;

    /// <summary>
    /// Optional tags that must be present on the damage result.
    /// </summary>
    [Export] public Godot.Collections.Array<CombatTag> RequiredTags { get; set; } = [];

    public override string RowText
        => $"Damage {RowWords.Band(MinDamage, MaxDamage) ?? "of any size"}{TagWords(RequiredTags)}";

    protected override bool CheckEvent(CombatLog log, IBlackboard bb)
    {
        return log.HasEvent<DamageResult>(r =>
        {
            if (r.Sustained) { return false; }

            if (r.FinalAmount < MinDamage || r.FinalAmount > MaxDamage)
            {
                return false;
            }

            return CombatTagMatcher.MatchesTags(r.Tags, RequiredTags, TagMatchMode.Any);
        });
    }
}
