namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Core.AI;
using Core.Shared.Attributes;
using Implementation.Shared;

/// <summary>
/// True while a flag on the blackboard is raised. <see cref="OnUsed"/> lowers it, so it stays up while the move or
/// step it would allow is still refused.
/// </summary>
[GlobalClass, Tool]
public partial class BBFlagCondition : AICondition
{
    /// <summary>
    /// The key/name of the boolean variable on the blackboard to check.
    /// </summary>
    [Export, BBKey, RequiredExport]
    public StringName BBFlagSignature { get; private set; } = null!;

    public override string RowText => $"{RowWords.Key(BBFlagSignature)} was raised";

    public override bool Check(Node agent, IBlackboard bb)
    {
        if (!bb.TryGet<bool>(BBFlagSignature, out var flag))
        {
            return false;
        }
        return flag;
    }

    public override void OnUsed(Node agent, IBlackboard bb)
    {
        if (bb.TryGet<bool>(BBFlagSignature, out var flag) && flag)
        {
            bb.Set(BBFlagSignature, false);
        }
    }

    #region Test Helpers
#if TOOLS
    internal void SetBBFlagSignature(StringName value) => BBFlagSignature = value;
#endif
    #endregion
}
