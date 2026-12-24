namespace Jmodot.Core.AI.HSM;

using System.Linq;
using BB;
using Godot.Collections;

/// <summary>
/// Determines how multiple conditions are combined when evaluating a transition.
/// </summary>
public enum ConditionOperator
{
    /// <summary>All conditions must pass for the transition to be valid (default).</summary>
    And,
    /// <summary>Any condition passing makes the transition valid.</summary>
    Or
}

/// <summary>
/// A data resource that defines a potential transition from one state to another.
/// It bundles a path to a target state with a set of conditions that can be combined
/// using AND or OR logic. This resource is scene-independent.
/// </summary>
[GlobalClass, Tool]
public partial class StateTransition : Resource
{
    /// <summary>
    /// The path to the state to transition to if all conditions are met.
    /// This path is relative to the State node that owns this transition.
    /// </summary>
    [Export(PropertyHint.NodePathValidTypes, "State")]
    public NodePath TargetStatePath { get; private set; }

    /// <summary>
    /// What must be true for this move to happen; Operator says whether that is all of them or any one.
    /// With no conditions the move never happens by itself: the state's own code must trigger it.
    /// A slot left empty counts as false.
    /// </summary>
    [Export]
    public Array<TransitionCondition> Conditions { get; private set; } = new();

    [Export] public bool CanPropagateUp { get; private set; } = false;

    #region Test Helpers
#if TOOLS
    internal void _TestSetTargetStatePath(NodePath path) => TargetStatePath = path;
#endif
    #endregion

    /// <summary>
    /// If true, this transition bypasses the old state's CanExit() and ExitHandshake().
    /// Use for urgent transitions like being hit, damaged, or interrupted.
    /// </summary>
    [Export] public bool Urgent { get; private set; } = false;

    /// <summary>
    /// How conditions are combined. And = all must pass. Or = any must pass.
    /// Default is And to preserve backwards compatibility.
    /// </summary>
    [Export] public ConditionOperator Operator { get; private set; } = ConditionOperator.And;

    /// <summary>
    /// Evaluates all conditions using the configured operator. An empty list is true; an empty slot is false.
    /// </summary>
    /// <param name="agent">The agent node being evaluated.</param>
    /// <param name="bb">The blackboard containing state data.</param>
    /// <returns>True if conditions are met according to the operator logic.</returns>
    public bool AreConditionsMet(Node agent, IBlackboard bb)
        => AreConditionsMet(agent, bb, Jmodot.Core.Combat.CombatLogMark.Origin);

    /// <summary>
    /// Evaluates each condition at most once, passing the emitting state's entry mark. An empty slot is false.
    /// </summary>
    public bool AreConditionsMet(Node agent, IBlackboard bb, in Jmodot.Core.Combat.CombatLogMark entry)
        => EvaluateConditions(agent, bb, in entry, null);

    /// <summary>
    /// Evaluates this transition's conditions as <see cref="AreConditionsMet(Node, IBlackboard)"/> does,
    /// leaving out the entry that is the same instance as <paramref name="skip"/>.
    /// A skipped entry is not counted: under <see cref="ConditionOperator.Or"/> it neither passes nor
    /// fails the transition, and a list holding only the skipped entry is true, as an empty list is.
    /// A <paramref name="skip"/> that is null or not in <see cref="Conditions"/> skips nothing.
    /// </summary>
    /// <param name="agent">The agent node being evaluated.</param>
    /// <param name="bb">The blackboard containing state data.</param>
    /// <param name="skip">The condition to leave out.</param>
    public bool AreConditionsMetExcept(Node agent, IBlackboard bb, TransitionCondition skip)
        => EvaluateConditions(agent, bb, Jmodot.Core.Combat.CombatLogMark.Origin, skip);

    private bool EvaluateConditions(Node agent, IBlackboard bb, in Jmodot.Core.Combat.CombatLogMark entry, TransitionCondition? skip)
    {
        bool any = false;
        for (int i = 0; i < Conditions.Count; i++)
        {
            var condition = Conditions[i];
            if (skip != null && ReferenceEquals(condition, skip)) { continue; }
            any = true;
            bool passed = condition.IsValid() && condition.Check(agent, bb, entry);
            if (Operator == ConditionOperator.And && !passed) { return false; }
            if (Operator == ConditionOperator.Or && passed) { return true; }
        }
        return !any || Operator == ConditionOperator.And;
    }

    /// <summary>
    /// Sets the conditions array. Used for testing.
    /// </summary>
    internal void SetConditions(Array<TransitionCondition> conditions)
    {
        Conditions = conditions;
    }

    /// <summary>
    /// Sets the condition operator. Used for testing.
    /// </summary>
    internal void SetOperator(ConditionOperator op)
    {
        Operator = op;
    }
}
