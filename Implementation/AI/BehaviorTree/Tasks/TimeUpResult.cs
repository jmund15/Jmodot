namespace Jmodot.Implementation.AI.BehaviorTree.Tasks;

/// <summary>How a step ends when its <see cref="BehaviorTask.TimeLimit"/> runs out.</summary>
public enum TimeUpResult
{
    /// <summary>The step fails, so its parent treats it as not done.</summary>
    Fail,

    /// <summary>The step succeeds, so its parent treats it as done.</summary>
    Succeed,
}
