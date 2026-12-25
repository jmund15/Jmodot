namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Core.AI;
using Core.Input;
using Implementation.AI.BB;
using Jmodot.Core.Shared.Attributes;

[GlobalClass, Tool]
public partial class InputIntentVector2MagnitudeCondition : AICondition
{
    /// <summary>The two-axis input this check reads, such as movement. A creature that gives no such input never passes.</summary>
    [Export, RequiredExport] private InputAction _requiredAction = null!;

    /// <summary>How far the input is pushed, to compare against: 0 is not at all, 1 is all the way.</summary>
    [Export] private float _requiredIntentMagnitude;

    /// <summary>How the push is compared with the magnitude above. Above 0 means any push at all.</summary>
    [Export] private NumericalConditionType _numericalCondition;

    public override string RowText
        => $"{RowWords.Slot(_requiredAction)} input {_numericalCondition.InWords()} {RowWords.Number(_requiredIntentMagnitude)}";

    public override bool Check(Node agent, IBlackboard bb)
    {
        var intentSource = bb.Get<IIntentSource>(BBDataSig.IntentSource);
        var intents = intentSource.GetPhysicsIntents();

        if (!intents.ContainsKey(_requiredAction))
        {
            return false;
        }
        var requiredIntent = intents[_requiredAction];
        if (!requiredIntent.TryGetVector2(out var vectorIntent))
        {
            return false;
        }
        return _numericalCondition.CalculateFloatCondition(vectorIntent!.Value.Length(), _requiredIntentMagnitude);
    }
}
