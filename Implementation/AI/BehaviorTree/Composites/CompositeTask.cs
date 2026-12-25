namespace Jmodot.Implementation.AI.BehaviorTree.Composites;

using System.Collections.Generic;
using System.Linq;
using Core.AI.BB;
using Tasks;

/// <summary>
/// An abstract base class for tasks that have children, such as Sequence, Selector, and Parallel.
/// It manages the collection of child tasks and provides common functionality.
/// </summary>
[GlobalClass, Tool]
public abstract partial class CompositeTask : BehaviorTask
{
    public IReadOnlyList<BehaviorTask> ChildTasks => _childTasks;
    private List<BehaviorTask> _childTasks = new();

    public override void Init(Node agent, IBlackboard bb)
    {
        base.Init(agent, bb);
        // Direct children only: a composite's children are the tasks authored directly under it.
        // A recursive walk leaks a nested leaf (e.g. a CowerAction under a gated Sequence) into its
        // ANCESTOR's child list, where a selector can pick the leaf directly and bypass every gate
        // between it and the ancestor.
        _childTasks = this.GetChildrenOfType<BehaviorTask>(includeSubChildren: false).ToList();
        foreach (var childTask in _childTasks)
        {
            childTask.Init(agent, bb);
        }
    }

    /// <summary>
    /// Why a child of this composite that never finishes would starve the rest, worded as the clause
    /// of a warning ("a Sequence branch with a later sibling, which this step would starve"), or null
    /// when the composite keeps serving its other children. Every composite answers, so a new one
    /// cannot silently skip the never-ending-step warning. It reads the authored scene children, so
    /// it answers in the editor, before Init.
    /// </summary>
    /// <param name="child">The child that never finishes, or holds the step that does not.</param>
    /// <param name="canStop">Whether a Run While check on it can still make it fail.</param>
    public abstract string? DescribeStarvationBy(BehaviorTask child, bool canStop);

    /// <summary>
    /// The answer a child that only its time limit ends must give for the steps after it to run. Null when either does.
    /// </summary>
    public virtual TimeUpResult? TimeUpResultFor(BehaviorTask child) => null;

    /// <summary>Whether this composite can succeed while <paramref name="child"/> never does.</summary>
    public virtual bool SucceedsWithout(BehaviorTask child) => AuthoredChildren().Count > 1;

    /// <summary>True, because a step inside can fail.</summary>
    public override bool CanFailEarly => true;

    protected bool HasStepAfter(BehaviorTask child) => AuthoredChildren().LastOrDefault() != child;

    /// <summary>The tasks authored directly under this composite; unlike <see cref="ChildTasks"/> they exist before Init.</summary>
    protected List<BehaviorTask> AuthoredChildren()
        => this.GetChildrenOfType<BehaviorTask>(includeSubChildren: false).ToList();

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (AuthoredChildren().Count == 0)
        {
            warnings.Add("Composite Task must have at least one child BehaviorTask.");
        }
        return warnings.Concat(base._GetConfigurationWarnings()).ToArray();
    }
}
