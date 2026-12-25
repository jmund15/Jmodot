namespace Jmodot.Examples.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Core.AI.HSM;
using Core.Input;
using Implementation.AI.BB;
using Jmodot.Core.Shared.Attributes;

[GlobalClass, Tool]
public partial class InputIntentVector2MagnitudeCondition : TransitionCondition
{
    [Export, RequiredExport] private InputAction _requiredAction = null!;
    [Export] private float _requiredIntentMagnitude;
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
