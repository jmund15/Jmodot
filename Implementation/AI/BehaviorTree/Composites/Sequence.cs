namespace Jmodot.Implementation.AI.BehaviorTree.Composites;

using Tasks;

using Core.AI;

/// <summary>
/// A composite task that executes its children in order. It succeeds only if all
/// of its children succeed. It fails as soon as one of its children fails.
/// </summary>
[GlobalClass, Tool]
public partial class Sequence : CompositeTask
{
    private int _runningChildIdx = -1;

    public override string? DescribeStarvationBy(BehaviorTask child, bool canStop)
        => HasStepAfter(child) ? "a Sequence branch with a later sibling, which this step would starve" : null;

    public override TimeUpResult? TimeUpResultFor(BehaviorTask child) => HasStepAfter(child) ? TimeUpResult.Succeed : null;

    public override bool SucceedsWithout(BehaviorTask child) => false;

    protected override void OnEnter()
    {
        base.OnEnter();
        _runningChildIdx = 0;
        if (ChildTasks.Count > 0)
        {
            var child = ChildTasks[_runningChildIdx];
            child.TaskStatusChanged += OnChildStatusChanged;
            child.Enter();
        }
        else
        {
            // A sequence with no children succeeds immediately.
            Status = TaskStatus.Success;
        }
    }

    protected override void OnExit()
    {
        base.OnExit();
        if (_runningChildIdx != -1 && _runningChildIdx < ChildTasks.Count)
        {
            var child = ChildTasks[_runningChildIdx];
            child.TaskStatusChanged -= OnChildStatusChanged;
            child.Exit();
        }
        _runningChildIdx = -1;
    }

    protected override void OnProcessPhysics(float delta)
    {
        if (_runningChildIdx >= 0 && _runningChildIdx < ChildTasks.Count)
        {
            ChildTasks[_runningChildIdx].ProcessPhysics(delta);
        }
    }

    protected override void OnProcessFrame(float delta)
    {
        if (_runningChildIdx >= 0 && _runningChildIdx < ChildTasks.Count)
        {
            ChildTasks[_runningChildIdx].ProcessFrame(delta);
        }
    }

    private void OnChildStatusChanged(TaskStatus newStatus)
    {
        if (newStatus is TaskStatus.Running or TaskStatus.Fresh) { return; }

        var currentChild = ChildTasks[_runningChildIdx];
        // Unsubscribe BEFORE Exit — Exit writes Status = Fresh, which would re-enter this handler.
        currentChild.TaskStatusChanged -= OnChildStatusChanged;
        // The composite contract: a self-terminated child is Exited AT termination. Once the index
        // advances past it, nothing — not even this composite's own OnExit — can reach it again, so
        // every claim, subscription and suspension it took would leak for the rest of the entity's life.
        currentChild.Exit();

        switch (newStatus)
        {
            case TaskStatus.Success:
                _runningChildIdx++;
                if (_runningChildIdx >= ChildTasks.Count)
                {
                    Status = TaskStatus.Success; // All children succeeded
                }
                else
                {
                    var nextChild = ChildTasks[_runningChildIdx];
                    nextChild.TaskStatusChanged += OnChildStatusChanged;
                    nextChild.Enter();
                }
                break;

            case TaskStatus.Failure:
                Status = TaskStatus.Failure; // One child failed, so the sequence fails
                break;
        }
    }
}
