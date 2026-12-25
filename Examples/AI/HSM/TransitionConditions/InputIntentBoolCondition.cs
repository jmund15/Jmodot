namespace Jmodot.Examples.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Core.AI.HSM;
using Core.Input;
using Implementation.AI.BB;
using Jmodot.Core.Shared.Attributes;

[GlobalClass, Tool]
public partial class InputIntentBoolCondition : TransitionCondition
{
    public override string RowText
        => $"{RowWords.Slot(_requiredAction)} is {(_requiredIntent ? "" : "not ")}pressed";

    [Export, RequiredExport] private InputAction _requiredAction = null!;
    [Export] private bool _requiredIntent;
    public override bool Check(Node agent, IBlackboard bb)
    {
        var intentSource = bb.Get<IIntentSource>(BBDataSig.IntentSource);
        var intents = intentSource.GetPhysicsIntents();

        if (!intents.ContainsKey(_requiredAction))
        {
            return false;
        }
        var requiredIntent = intents[_requiredAction];
        if (!requiredIntent.TryGetBool(out var boolIntent))
        {
            return false;
        }
        return boolIntent!.Value == _requiredIntent;
    }
}
