namespace Jmodot.Implementation.AI.Navigation.Goals;

using System.Collections.Generic;
using Core.AI;
using Core.AI.BB;
using Core.AI.Navigation.Considerations;
using Core.Movement;
using Godot;
using Implementation.AI.BB;
using Implementation.Shared;
using Jmodot.AI.Navigation;
using Jmodot.Implementation.AI.Navigation.Targets;

/// <summary>
/// Walks a navmesh route to the target's last known position and succeeds inside the arrive band.
/// Hosted by a MoveAction, which claims navigation-only control for the step so the route is
/// followed through doors and around walls; fails when the target is gone, or when the navmesh keeps
/// refusing it (<see cref="UnreachableRequestLimit"/>). For a straight line with no navmesh, use
/// <see cref="ApproachGoal3D"/>.
/// </summary>
[GlobalClass, Tool]
public partial class NavApproachGoal3D : TargetedMovementGoal3D
{
    /// <summary>
    /// Distance from the target at which pursuit succeeds. Empty: follow the last known position
    /// until the memory fades. Walks a navmesh route; use ApproachGoal3D for a straight line.
    /// </summary>
    [Export] public RangeBandResource? Band { get; private set; }

    /// <summary>
    /// Path requests in a row the navmesh may refuse as unreachable before the goal fails, for a target that
    /// can rest off the navmesh. 0 never gives up: a chase whose target can step back onto the mesh keeps trying.
    /// </summary>
    [Export(PropertyHint.Range, "0,120,1")]
    public int UnreachableRequestLimit { get; private set; }

    public override SteeringControlMode ControlMode => SteeringControlMode.NavigationOnly;

    public override GoalDistanceBand? DistanceBand
        => RangeBandResource.IsValid(Band)
            ? new GoalDistanceBand(Band!.MinRange, Band.MaxRange,
                Target?.Geometry ?? TargetSampleGeometry.Member)
            : null;

    public override AIConsiderationRuntime? CreateRuntime(IBlackboard? bb) => new NavApproachRuntime();

    public override void OnEnter(in MovementGoalContext ctx, AIConsiderationRuntime? runtime)
    {
        if (runtime is not NavApproachRuntime rt) { return; }

        ctx.BB.TryGet<AINavigator3D>(BBDataSig.AINavComp, out var nav);
        rt.Navigator = nav;
        rt.PendingFirstRequest = true;
        rt.Unreachable = UnreachableRequestLimit > 0 ? new NavUnreachableStreak(UnreachableRequestLimit) : null;
    }

    public override GoalStatus Advance(in MovementGoalContext ctx, AIConsiderationRuntime? runtime)
    {
        var sample = ResolveTarget(ctx, runtime);
        if (Band != null && !RangeBandResource.IsValid(Band)) { return GoalStatus.Failed; }
        if (sample.State != TargetSampleState.Resolved) { return GoalStatus.Failed; }

        if (runtime is not NavApproachRuntime { Navigator: { } nav } rt)
        {
            if (runtime is NavApproachRuntime { WarnedNoNavigator: false } unwarned)
            {
                unwarned.WarnedNoNavigator = true;
                JmoLogger.Warning(this, $"Goal '{ResourceName}': no AINavigator3D on the blackboard, cannot pursue.");
            }
            return GoalStatus.Failed;
        }

        if (RangeBandResource.HasArrived(sample.NearestDistance, Band)) { return GoalStatus.Succeeded; }

        if (rt.PendingFirstRequest)
        {
            if (!nav.IsMapReady()) { return GoalStatus.Running; }
            rt.PendingFirstRequest = false;
        }

        Vector3 destination = sample.Members[0].Position;
        NavReqPathResponse response = nav.RequestNewNavPath(destination);
        if (rt.Unreachable?.Record(response) != true) { return GoalStatus.Running; }

        JmoLogger.Warning(this, $"Goal '{ResourceName}': the target at {destination} was unreachable for "
            + $"{UnreachableRequestLimit} path requests in a row, so the goal gives up.");
        return GoalStatus.Failed;
    }

    public override void OnExit(in MovementGoalContext ctx, AIConsiderationRuntime? runtime)
    {
        if (runtime is NavApproachRuntime { Navigator: { } nav }) { nav.ClearPath(); }
    }

    public override string[] GetResourceConfigurationWarnings()
    {
        var warnings = new List<string>(base.GetResourceConfigurationWarnings());
        if (Band != null && RangeBandResource.UnusableWarning(Band, "Band") is { } unusable)
        {
            warnings.Add(unusable);
        }
        return warnings.ToArray();
    }

    public override string[] GetAgentWarnings(Node agent)
    {
        var warnings = new List<string>(base.GetAgentWarnings(agent));
        var missing = ConfigWarnings.RequireEntitySibling<AINavigator3D>(agent,
            "Navmesh pursuit needs an AINavigator3D on this entity.");
        if (missing != null) { warnings.Add(missing); }
        return warnings.ToArray();
    }

    /// <summary>
    /// Per-agent pursuit state: the navigator, the first-request wait, the no-navigator log latch and the
    /// refused-request count, which is null when the goal never gives up.
    /// </summary>
    public sealed class NavApproachRuntime : TargetRuntime
    {
        public AINavigator3D? Navigator;
        public bool PendingFirstRequest;
        public bool WarnedNoNavigator;
        public NavUnreachableStreak? Unreachable;
    }

    #region Test Helpers
#if TOOLS
    internal void SetBandForTest(RangeBandResource? band) => Band = band;
    internal void SetUnreachableRequestLimitForTest(int limit) => UnreachableRequestLimit = limit;
#endif
    #endregion
}
