namespace Jmodot.Implementation.AI.BehaviorTree.Composites;

using System.Linq;
using Tasks;

/// <summary>
/// A priority-fallback composite ("Priority Selector with conditional abort"). Identical to
/// <see cref="Selector"/> for terminal-status propagation (succeeds when any child succeeds,
/// fails only when all fail), but additionally polls higher-priority siblings each tick:
/// when a higher-priority child's <see cref="Tasks.BehaviorTask.ConditionsMet"/> becomes true
/// while a lower-priority child is running, the running child is exited and the higher-priority
/// child takes over.
/// <para>
/// Use this composite when long-running children have guard conditions that may become true
/// mid-execution and should be allowed to preempt. Canonical case: a ranged enemy whose attack
/// branch (gated by <c>RangeCheckCondition</c>) should preempt a flee/approach branch once the
/// enemy enters firing range, even if the approach action is still returning Running.
/// </para>
/// <para>
/// A child with no checks and no cooldown is always ready: above the running child, it takes over on the next
/// tick. Give a child that should wait a <see cref="Tasks.BehaviorTask.StartWhen"/> or
/// <see cref="Tasks.BehaviorTask.RunWhile"/> check, or a <see cref="Tasks.BehaviorTask.Cooldown"/>.
/// </para>
/// <para>
/// Selector-vs-ReactiveSelector decision: choose <see cref="Selector"/> when long-running
/// children should NOT be preempted (the textbook "memoize first running child" semantic);
/// choose ReactiveSelector when a higher-priority guard transition should claim the wheel
/// from a lower-priority running action.
/// </para>
/// </summary>
[GlobalClass, Tool]
public partial class ReactiveSelector : PrioritySelectorBase
{
    protected override void OnTickStart() => TryReactivePreempt();

    // It breaks off the running child for the ones above it. The ones below wait for that child to fail.
    public override string? DescribeStarvationBy(BehaviorTask child, bool canStop)
        => !canStop && AuthoredChildren().LastOrDefault() != child
            ? "a ReactiveSelector branch with a later sibling, which this step would starve"
            : null;

    /// <summary>
    /// Scans children with index &lt; _runningChildIdx (higher priority than the current).
    /// On the first such child whose conditions are met, preempts the current child and
    /// transfers execution to the higher-priority candidate. If the candidate's Enter fails
    /// (e.g., condition flipped between poll and enter, or other guard fires), the standard
    /// child-status cascade in <see cref="PrioritySelectorBase.OnChildStatusChanged"/> advances
    /// to the next child — same fallback semantics as a normal Selector.
    /// </summary>
    private void TryReactivePreempt()
    {
        if (_runningChildIdx <= 0) { return; } // already at highest priority, or not running

        for (int i = 0; i < _runningChildIdx; i++)
        {
            var candidate = ChildTasks[i];
            if (!candidate.ConditionsMet()) { continue; }

            // Preempt: detach + exit current, attach + enter candidate.
            // Order matters: unsubscribe BEFORE Exit so the implicit Status = Fresh in
            // BehaviorTask.Exit doesn't re-enter OnChildStatusChanged.
            var current = ChildTasks[_runningChildIdx];
            current.TaskStatusChanged -= OnChildStatusChanged;
            current.Exit();

            _runningChildIdx = i;
            candidate.TaskStatusChanged += OnChildStatusChanged;
            candidate.Enter();
            return;
        }
    }
}
