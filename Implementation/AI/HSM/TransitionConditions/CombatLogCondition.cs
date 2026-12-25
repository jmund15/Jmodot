namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Core.Combat;
using Godot;
using Implementation.AI.BB;
using Implementation.Combat;
using Jmodot.Core.AI.BB;
using Jmodot.Core.AI;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;

/// <summary>
/// Abstract base for any condition that checks the Combat Event Log.
/// Handles the safe retrieval of the log from the Blackboard.
/// </summary>
[Tool]
public abstract partial class CombatLogCondition : AICondition
{
    public override bool Check(Node agent, IBlackboard bb)
    {
        // 1. Safe Retrieval
        // We use the constant key from the Integrator to ensure type safety.
        if (!bb.TryGet(BBDataSig.CombatLog, out CombatLog? log))
        {
            if (IsFirstReport(agent, "log"))
            {
                JmoLogger.Warning(this, "Couldn't find combat log!", agent);
            }
            // If there is no log, no combat events could have possibly happened.
            return false;
        }

        return CheckEvent(log!, bb);
    }

    /// <summary>
    /// Implemented by subclasses to query the specific event type. <paramref name="bb"/> is the checked entity's
    /// blackboard; a condition reads what it needs from it and keeps no per-evaluation state, because one Resource
    /// serves every entity that authors it.
    /// </summary>
    protected abstract bool CheckEvent(CombatLog log, IBlackboard bb);

    /// <summary>The tail of a check's row words that names the tags it asks for, or nothing when it asks for none.</summary>
    protected static string TagWords(System.Collections.Generic.IEnumerable<CombatTag?>? tags, string joiner = "or")
        => RowWords.List(tags, joiner, string.Empty) is { Length: > 0 } names ? $", tagged {names}" : string.Empty;
}
