namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Core.AI;
using Core.Input;
using Implementation.AI.BB;
using Jmodot.Core.Shared.Attributes;

[GlobalClass, Tool]
public partial class InputIntentBoolCondition : AICondition
{
    public override string RowText
        => $"{RowWords.Slot(_requiredAction)} is {(_requiredIntent ? "" : "not ")}pressed";

    /// <summary>The input this check reads, such as punch or cast. A creature that gives no such input never passes.</summary>
    [Export, RequiredExport] private InputAction _requiredAction = null!;

    /// <summary>Ticked: passes while the input is on. Unticked: passes while it is off, which works only for an input the profile reads as held; a press or release input reports only the moment it happens.</summary>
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
