namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Core.AI;
using Implementation.Shared;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// True while a yes/no value on the blackboard equals <see cref="Value"/>.
/// </summary>
[GlobalClass, Tool]
public partial class BBBoolCondition : AICondition
{
    public override string RowText => $"{RowWords.Key(BBSignature)} is {(Value ? "on" : "off")}";

    /// <summary>
    /// The key/name of the variable on the blackboard to check.
    /// </summary>
    [Export, BBKey, RequiredExport] public StringName BBSignature { get; private set; } = null!;

    /// <summary>Ticked: passes while the value is on. Unticked: passes while it is off. A key nothing has written never passes, and logs a warning.</summary>
    [Export] public bool Value { get; private set; }

    public override bool Check(Node agent, IBlackboard bb)
    {
        if (!bb.TryGet<bool>(BBSignature, out var bbVal))
        {
            JmoLogger.Warning(this, $"BB key '{BBSignature}' not found — defaulting to false.");
            return false;
        }

        return bbVal == Value;
    }
}
