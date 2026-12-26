namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Core.AI;
using Core.Shared.Attributes;
using Godot;
using Implementation.AI.BehaviorTree.Tasks;

/// <summary>
/// Gates its task on a <see cref="CooldownChannel"/> being elapsed. For a cooldown
/// several steps or systems share; a step's own rest is its <see cref="BehaviorTask.Cooldown"/>.
/// </summary>
/// <remarks>
/// This condition never arms the cooldown; the system that performs the gated event calls
/// <see cref="CooldownChannel.Arm(IBlackboard)"/> on the SAME authored channel resource.
/// </remarks>
[GlobalClass, Tool]
public partial class BBCooldownReadyCondition : AICondition
{
    /// <summary>The cooldown this task waits on. Required — an unset channel must fail loud, never read as permanently ready.</summary>
    [Export, RequiredExport] public CooldownChannel Channel { get; private set; } = null!;

    public override string RowText => $"{RowWords.Key(Channel?.ReadyAtKey)} has recharged";

    public override bool Check(Node agent, IBlackboard bb) => Channel.IsReady(bb);

    #region Test Helpers
#if TOOLS
    internal void SetChannelForTest(CooldownChannel value) => this.Channel = value;
#endif
    #endregion
}
