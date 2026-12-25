namespace Jmodot.Core.AI.HSM;

/// <summary>How a list of conditions combines into one answer.</summary>
public enum ConditionOperator
{
    /// <summary>Every condition must pass.</summary>
    And,

    /// <summary>One passing condition is enough.</summary>
    Or,
}
