namespace Jmodot.Core.AI.HSM;

using BB;
using Godot.Collections;
using Jmodot.Core.Combat;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;

/// <summary>
/// The conditions under which a state machine moves from one state to another. <see cref="StateTransition"/> adds
/// where a state goes; <see cref="StateEntryRule"/> sits on the state that is entered.
/// </summary>
[GlobalClass, Tool]
public abstract partial class MoveRule : Resource, IResourceConfigurationWarnings
{
    /// <summary>What must be true for this move to happen: all of them. A slot left empty counts as false.</summary>
    [Export]
    public Array<AICondition> Conditions { get; private set; } = new();

    /// <summary>Whether the move happens even when the running state asks to finish first (its <c>CanExit</c>).</summary>
    public abstract bool Urgent { get; protected set; }

    /// <summary>
    /// Whether this move can ever happen: it holds at least one condition. A move without one is a mistake, not a
    /// move that is always open, so whoever lists the moves leaves it out.
    /// </summary>
    public bool CanHappen => Conditions.Count > 0;

    /// <summary>
    /// Whether every condition passes; an empty slot is false. With no condition it is true and says nothing, so ask
    /// it only of a move that <see cref="CanHappen"/>.
    /// </summary>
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
    public bool AreConditionsMetExcept(Node agent, IBlackboard bb, AICondition skip)
        => AllPass(agent, bb, CombatLogMark.Origin, skip);

    /// <summary>
    /// Throws the first setup fault of this move's conditions. Its state calls it once, when the state starts up. An
    /// empty slot passes, because the move already counts it as false.
    /// </summary>
    /// <param name="path">Where this move sits on <paramref name="host"/>, for the message.</param>
    /// <param name="host">The state that holds this move.</param>
    /// <param name="agent">The entity the conditions run on.</param>
    public void Validate(string path, Node host, Node agent)
    {
        for (var i = 0; i < Conditions.Count; i++)
        {
            ConfigWarnings.RequireValidSlot($"{path} › Conditions[{i}]", Conditions[i], host, agent);
        }
    }

    public string[] GetResourceConfigurationWarnings()
        => CanHappen
            ? System.Array.Empty<string>()
            : new[] { "has no Conditions, so this move never happens. Add the check that should cause it." };

    private bool AllPass(Node agent, IBlackboard bb, in CombatLogMark entry, AICondition? skip)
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
    internal void SetConditions(Array<AICondition> conditions) => Conditions = conditions;
    internal void SetUrgent(bool urgent) => Urgent = urgent;
#endif
    #endregion
}
