namespace Jmodot.Core.AI;

using System.Collections.Generic;
using BB;
using Combat;
using Shared;

/// <summary>
/// One thing that must be true, asked by a move between states or by a step of a behavior tree. Any check goes in
/// any slot. One Resource serves every creature that authors it, so a check keeps nothing between calls that
/// could change an answer; what it has to remember goes on the creature's blackboard.
/// </summary>
[GlobalClass, Tool]
public abstract partial class AICondition : Resource, IRowText
{
    private HashSet<(ulong Creature, string Fault)>? _reported;

    /// <summary>
    /// True the first time <paramref name="fault"/> is met on <paramref name="agent"/>. A check is asked every tick,
    /// so it logs a fault only when this says so. It is for the log only and never changes an answer.
    /// </summary>
    protected bool IsFirstReport(Node? agent, string fault)
        => (_reported ??= new()).Add((agent?.GetInstanceId() ?? 0, fault));

    /// <summary>What this check tests, in words. The default names its type; a check with numbers or slots says them.</summary>
    public virtual string RowText => RowWords.OfType(GetType());

    /// <summary>
    /// What this check sees right now, such as "target at 4.2 m", for the reason a step did not start. Null when
    /// <see cref="RowText"/> says enough.
    /// </summary>
    public virtual string? Sees(Node agent, IBlackboard bb) => null;

    /// <summary>
    /// Whether it is true now. Asking changes nothing: a check is asked many times per tick, and a move it allows can
    /// still be refused.
    /// </summary>
    public abstract bool Check(Node agent, IBlackboard bb);

    /// <summary>
    /// The same question, with the moment its host counts from: when the state was entered, when the step started
    /// (Run While), or when the step's tree started (Start When). Override it to leave older hits out.
    /// </summary>
    public virtual bool Check(Node agent, IBlackboard bb, in CombatLogMark since) => Check(agent, bb);

    /// <summary>
    /// Called once when the move this check allowed is made, or when its step starts. Override it to use up what made
    /// the check true. It runs for every check in the list.
    /// </summary>
    public virtual void OnUsed(Node agent, IBlackboard bb) { }

    /// <summary>Whether this check uses itself up: its type overrides <see cref="OnUsed"/>.</summary>
    public bool IsOneShot => ((System.Action<Node, IBlackboard>)OnUsed).Method.DeclaringType != typeof(AICondition);
}
