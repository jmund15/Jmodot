namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Jmodot.Core.AI.BB;
using Core.Combat;
using Core.Combat.Reactions;
using Godot;

/// <summary>
/// A transition condition that checks if a StatusResult with specific tags
/// was logged this physics frame. Used for triggering state transitions
/// when a status effect (like Freeze, Stun) is applied.
/// </summary>
[GlobalClass, Tool]
public partial class StatusAppliedCondition : CombatLogCondition
{
    /// <summary>
    /// Optional tags that must be present on the StatusResult's Runner.
    /// If empty, any StatusResult will trigger the condition.
    /// </summary>
    [Export] public Godot.Collections.Array<CombatTag> RequiredTags { get; set; } = [];

    public override string RowText => $"Status applied: {RowWords.List(RequiredTags, "or", "any")}";

    protected override bool CheckEvent(CombatLog log, IBlackboard bb)
    {
        return log.HasEvent<StatusResult>(r =>
        {
            return CombatTagMatcher.MatchesTags(r.Runner?.Tags, RequiredTags, TagMatchMode.Any);
        });
    }
}
