namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

public enum NumericalConditionType
{
    GreaterThan,
    LessThan,
    EqualTo,
    NotEqualTo,
}

public static class NumericalConditionLogic
{
    /// <summary>The comparison as a check's row words say it, with the value to follow.</summary>
    public static string InWords(this NumericalConditionType conditionType) => conditionType switch
    {
        NumericalConditionType.GreaterThan => "above",
        NumericalConditionType.LessThan => "below",
        NumericalConditionType.EqualTo => "exactly",
        NumericalConditionType.NotEqualTo => "other than",
        _ => "against",
    };

    public static bool CalculateFloatCondition(this NumericalConditionType conditionType, float baseValue, float valueToCompare)
    {
        switch (conditionType)
        {
            case NumericalConditionType.GreaterThan:
                if (baseValue > valueToCompare)
                {
                    return true;
                }

                return false;
            case NumericalConditionType.LessThan:
                if (baseValue < valueToCompare)
                {
                    return true;
                }
                return false;
            case NumericalConditionType.EqualTo:
                if (Mathf.IsEqualApprox(baseValue, valueToCompare))
                {
                    return true;
                }
                return false;
            case NumericalConditionType.NotEqualTo:
                if (!Mathf.IsEqualApprox(baseValue, valueToCompare))
                {
                    return true;
                }
                return false;
            default:
                return false;
        }
    }
}
