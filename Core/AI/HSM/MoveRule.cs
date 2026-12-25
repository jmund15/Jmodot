namespace Jmodot.Core.AI.HSM;

using BB;
using Godot.Collections;
using Jmodot.Core.Combat;

/// <summary>
/// The conditions under which a state machine moves from one state to another. <see cref="StateTransition"/> adds
/// where a state goes; <see cref="StateEntryRule"/> sits on the state that is entered.
/// </summary>
[GlobalClass, Tool]
public abstract partial class MoveRule : Resource
{
    /// <summary>What must be true for this move to happen: all of them. A slot left empty counts as false.</summary>
    [Export]
    public Array<TransitionCondition> Conditions { get; private set; } = new();

    /// <summary>Whether the move happens even when the running state asks to finish first (its <c>CanExit</c>).</summary>
    public abstract bool Urgent { get; protected set; }

    /// <summary>Whether every condition passes. An empty list is true; an empty slot is false.</summary>
    public bool AreConditionsMet(Node agent, IBlackboard bb) => AreConditionsMet(agent, bb, CombatLogMark.Origin);

    /// <summary>
    /// Whether every condition passes, given the moment the running state was entered. Each condition is asked at
    /// most once.
    /// </summary>
    public bool AreConditionsMet(Node agent, IBlackboard bb, in CombatLogMark entry)
        => AllPass(agent, bb, in entry, null);

    /// <summary>
    /// The same answer with one condition left out, matched by instance. A list that holds only
    /// <paramref name="skip"/> is true, as an empty list is.
    /// </summary>
    public bool AreConditionsMetExcept(Node agent, IBlackboard bb, TransitionCondition skip)
        => AllPass(agent, bb, CombatLogMark.Origin, skip);

    private bool AllPass(Node agent, IBlackboard bb, in CombatLogMark entry, TransitionCondition? skip)
    {
        foreach (var condition in Conditions)
        {
            if (skip != null && ReferenceEquals(condition, skip)) { continue; }
            if (!condition.IsValid() || !condition.Check(agent, bb, entry)) { return false; }
        }
        return true;
    }

    #region Test Helpers
#if TOOLS
    internal void SetConditions(Array<TransitionCondition> conditions) => Conditions = conditions;
    internal void SetUrgent(bool urgent) => Urgent = urgent;
#endif
    #endregion
}
