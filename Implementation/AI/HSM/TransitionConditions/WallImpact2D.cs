namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using System.Linq;
using Actors;
using BB;
using Core.AI.BB;
using Core.Combat;
using Core.Combat.EffectDefinitions;
using Core.Combat.Reactions;
using Core.Stats;
using Implementation.Combat;
using Implementation.Movement.Strategies;
using Jmodot.Core.Shared;
using Shared;

/// <summary>
/// Passes for a short while after the body ran into a wall fast enough and squarely enough. What is a wall is the
/// body's <see cref="MovementComponent2D.WallLayers"/>. It reads
/// <see cref="WallHit2D"/> from the body's combat log, so the body needs a <see cref="CombatLogger"/>. As a state's rule
/// it counts only walls met since the running state was entered.
/// </summary>
[GlobalClass, Tool]
public partial class WallImpact2D : CombatLogCondition, IAgentConfigurationWarnings
{
    private const float Slack = 0.01f;

    /// <summary>
    /// The slowest the body may have been going into the wall, in units per second. Empty takes any speed. A
    /// <see cref="TopSpeedDefinition2D"/> asks for a share of the body's own top speed.
    /// </summary>
    [Export] public BaseFloatValueDefinition? MinSpeed { get; private set; }

    /// <summary>How far off straight on the body may have met the wall. 90 takes every hit.</summary>
    [Export(PropertyHint.Range, "0,90,1,suffix:°")] public float MaxAngle { get; private set; } = 90f;

    /// <summary>
    /// How long after a hit this still passes. States run before the body moves, so a hit is always a tick old when a
    /// state first sees it: keep this above one tick.
    /// </summary>
    [Export(PropertyHint.Range, "0.02,1,0.01,or_greater,suffix:s")] public float LookbackSeconds { get; private set; } = 0.1f;

    public override string RowText
        => $"Hit a wall{(MinSpeed == null ? "" : $" at {RowWords.Slot(MinSpeed)} or faster")}, within "
           + $"{RowWords.Number(MaxAngle)}° of straight on";

    // Without a log the base answers, and says so once.
    public override bool Check(Node agent, IBlackboard bb, in CombatLogMark entry)
        => bb.TryGet(BBDataSig.CombatLog, out CombatLog? log) && log != null ? Met(log, bb, entry) : Check(agent, bb);

    protected override bool CheckEvent(CombatLog log, IBlackboard bb) => Met(log, bb, CombatLogMark.Origin);

    private bool Met(CombatLog log, IBlackboard bb, CombatLogMark since)
    {
        bb.TryGet<IStatProvider>(BBDataSig.Stats, out var stats);
        var slowest = MinSpeed?.ResolveFloatValue(stats) ?? 0f;
        return log.PeakDecayedSince<WallHit2D>(since, LookbackSeconds, hit => Counts(hit, slowest) ? 1f : 0f) > 0f;
    }

    private bool Counts(WallHit2D hit, float slowest)
        => hit.Velocity.Length() >= slowest - Slack
           && Mathf.Abs(Mathf.RadToDeg(hit.Velocity.AngleTo(-hit.Normal))) <= MaxAngle + Slack;

    public string[] GetAgentAdvice(Node agent)
    {
        if (ConfigWarnings.IsPartOpenedAlone(agent)) { return []; }

        var parts = EntityLookup.EntityOf(agent).FindChildren("*", string.Empty, true, false);
        var warnings = new System.Collections.Generic.List<string>();
        if (!parts.Any(ConfigWarnings.RunsScript<CombatLogger>)) { warnings.Add("Needs a CombatLogger on this entity, which is where wall hits are kept."); }
        var noMover = ConfigWarnings.RequireEntitySibling<MovementComponent2D>(agent, "Needs a MovementComponent2D on this entity.");
        if (noMover != null) { warnings.Add(noMover); }

        return warnings.ToArray();
    }
}
