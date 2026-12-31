namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using BB;
using Core.AI;
using Core.AI.BB;
using Core.Combat;
using Jmodot.Core.Shared;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// Passes exactly when another check does not. Point it at the same saved check another rule uses, so the two always
/// split at the same numbers.
/// </summary>
[GlobalClass, Tool]
public partial class NotCondition : AICondition, IResourceConfigurationWarnings
{
    /// <summary>The check to turn round.</summary>
    [Export, RequiredExport] public AICondition Condition { get; private set; } = null!;

    public override string RowText => $"Not: {RowWords.Slot(Condition)}";

    public override string? Sees(Node agent, IBlackboard bb) => Condition.Sees(agent, bb);

    public override bool Check(Node agent, IBlackboard bb) => !Condition.Check(agent, bb);

    public override bool Check(Node agent, IBlackboard bb, in CombatLogMark since) => !Condition.Check(agent, bb, since);

    public string[] GetResourceConfigurationWarnings()
        => Condition is { IsOneShot: true }
            ? ["Condition uses itself up when it passes, and here it never passes. Choose a check that keeps nothing."]
            : [];
}
