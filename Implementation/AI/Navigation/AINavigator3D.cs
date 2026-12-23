namespace Jmodot.Implementation.AI.Navigation;

using System.Collections.Generic;
using Core.AI.BB;
using Core.AI.Navigation;
using Shared;


/// <summary>
/// A pure "driver" component responsible for low-level agent movement. It uses Godot's
/// NavigationAgent3D to handle pathfinding and avoidance. Its primary job is to accept
/// a high-level desired velocity and translate it into a safe velocity for the parent
/// physics body to use. It has no knowledge of *why* it is moving, only *how*.
/// It has no knowledge on *what* it is moving towards, only *where*.
/// </summary>
[Tool]
[GlobalClass]
public partial class AINavigator3D : NavigationAgent3D, IBlackboardProvider
{
    /// <summary>
    /// Published in Phase 0 so nav-consuming components and BT actions resolve the navigator
    /// without the entity root republishing it by hand.
    /// </summary>
    public (StringName Key, object Value)? Provision => (BB.BBDataSig.AINavComp, this);

    private Node3D _ownerAgent = null!;
    private NavigationProfile _activeProfile= null!;

    /// <summary>
    /// To prevent excessive path requests, new navigation commands to a position within this
    /// distance (in meters) of the last calculated path's target will be ignored.
    /// </summary>
    [ExportGroup("Pathing Optimization")]
    [Export(PropertyHint.Range, "0.1, 5.0, 0.1")]
    public float RecalculationThreshold { get; private set; } = 1.0f;

    /// <summary>
    /// Stores the destination of the last successful path calculation. This is used to
    /// compare against new requests to prevent redundant pathfinding.
    /// </summary>
    private Vector3 _lastCalculatedTargetPath;

    private readonly UnreachableWarningLatch _unreachableWarnings = new();

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (GetOwnerOrNull<CharacterBody3D>() == null)
        {
            warnings.Add(
                "AINavigator3D should be a child of a CharacterBody3D (or other physics body) to function correctly.");
        }

        return warnings.ToArray();
    }

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
        {
            return;
        }
        _ownerAgent = GetOwner<Node3D>();
        // This component is useless without an owner.
        if (_ownerAgent == null)
        {
            JmoLogger.Error(this, "Owner is not a Node3D. Disabling component.");
            SetPhysicsProcess(false);
            return;
        }
        // Initialize last calced path
        _lastCalculatedTargetPath = _ownerAgent.GlobalPosition;
        // Connect to signals for automatic state handling.
        TargetReached += OnTargetReached;
    }

    public override void _PhysicsProcess(double delta)
    {
        // probably shouldn't do anything here, keep frame logic to other agents
    }

    /// <summary>
    /// Returns true if the navigation map has completed at least two synchronization cycles.
    /// The first sync (iteration 1) processes uploaded region data but MapGetClosestPoint
    /// returns incorrect results. The second sync makes the data fully queryable.
    /// </summary>
    public bool IsMapReady() => NavigationServer3D.MapGetIterationId(GetNavigationMap()) >= 2;

    /// <summary>
    /// Whether the agent can walk to <paramref name="globalPosition"/> from where it stands: a path over the mesh, links
    /// included, ends near enough to it. Stricter than <see cref="RequestNewNavPath"/>, which also accepts a point on a
    /// piece of mesh the agent cannot get to and then walks as close as it can. Sets no path and logs nothing. True while
    /// the map is not ready, because nothing is refused yet.
    /// </summary>
    /// <remarks>
    /// Runs a synchronous path query for every point that lies near the mesh, and the answer changes as the agent moves.
    /// To ask about several candidates every frame, go through <see cref="NavReachCache"/>.
    /// </remarks>
    public virtual bool CanPathTo(Vector3 globalPosition)
    {
        if (!IsMapReady()) { return true; }
        if (!TryFindNavPoint(globalPosition, out Vector3 navPoint, out _, out _)) { return false; }

        Vector3[] path = QueryPath(navPoint);
        return path.Length > 0 && NavReachability.IsReachable(globalPosition, path[^1], out _, out _);
    }

    /// <summary>The path from the agent to <paramref name="destination"/>. When the mesh does not connect them it ends at the
    /// nearest point the agent can get to.</summary>
    private Vector3[] QueryPath(Vector3 destination, bool optimize = true)
        => NavigationServer3D.MapGetPath(
            GetNavigationMap(), _ownerAgent.GlobalPosition, destination, optimize, NavigationLayers);

    /// <summary>The mesh point nearest to <paramref name="target"/>, and whether it is near enough to stand in for it.</summary>
    private bool TryFindNavPoint(Vector3 target, out Vector3 navPoint, out float planarDelta, out float verticalDelta)
    {
        navPoint = NavigationServer3D.MapGetClosestPoint(GetNavigationMap(), target);
        return NavReachability.IsReachable(target, navPoint, out planarDelta, out verticalDelta);
    }

    /// <summary>
    /// Sets the target position for the navigation agent. This is the primary method
    /// for commanding the agent to move to a new location.
    /// </summary>
    /// <param name="globalPosition">The global position to navigate to.</param>
    /// <param name="overridePathCalcThresh">If set, overrides the default path calculation threshold.</param>
    public NavReqPathResponse RequestNewNavPath(Vector3 globalPosition, float? overridePathCalcThresh = null)
    {
        float calcThreshold = overridePathCalcThresh ?? RecalculationThreshold;
        if (calcThreshold > 0f && TargetPosition.DistanceTo(globalPosition) < calcThreshold)
        {
            return NavReqPathResponse.TooCloseToPrevTarget;
        }

        if (!IsMapReady())
        {
            return NavReqPathResponse.MapNotReady;
        }

        if (TryFindNavPoint(globalPosition, out Vector3 closestPointOnNavmesh, out float planarDelta, out float verticalDelta))
        {
            // Snap to the nav mesh surface for accurate path calculation and target-reached detection.
            TargetPosition = closestPointOnNavmesh;
            _lastCalculatedTargetPath = closestPointOnNavmesh;
            _unreachableWarnings.Reset();
            return NavReqPathResponse.Success;
        }

        if (_unreachableWarnings.ShouldWarn(out int suppressed))
        {
            JmoLogger.Warning(this,
                $"[Navigator] Nav target unreachable: candidate={globalPosition}, " +
                $"closestNavPoint={closestPointOnNavmesh}, planar={planarDelta:F2}/{NavReachability.PlanarToleranceMeters:F2}, " +
                $"vertical={verticalDelta:F2}/{NavReachability.VerticalToleranceMeters:F2}" +
                (suppressed > 0 ? $" (previous episode suppressed {suppressed} repeats)" : string.Empty));
        }

        return NavReqPathResponse.Unreachable;
    }

    /// <summary>
    /// Stops all navigation and clears the current path. A navigator whose <c>_Ready</c> has not
    /// resolved its owner has no path to clear, so the call does nothing.
    /// </summary>
    public void ClearPath()
    {
        if (_ownerAgent == null) { return; }

        TargetPosition = _ownerAgent.GlobalPosition;
        _lastCalculatedTargetPath = _ownerAgent.GlobalPosition;
    }

    /// <summary>
    /// This is the core update method. The AIAgent calls this every frame, providing the
    /// final desired direction from the steering system. This method sets the agent's
    /// desired velocity for the Godot NavigationServer to process.
    /// </summary>
    /// <param name="desiredVelocity">The normalized direction vector from the AISteeringProcessor.</param>
    public void UpdateVelocity(Vector3 desiredVelocity)
    {
        // If there's no path, we just use the steering direction directly.
        // This is useful for wandering, local avoidance, etc.
        Velocity = desiredVelocity;

        // // If we are on a path, blend the strict path direction with the desired steering direction.
        // // This allows the AI to follow a path while still reacting to its environment (e.g., dodging).
        // Vector3 nextPathPos = GetNextPathPosition();
        // Vector3 navDirection = _ownerAgent.GlobalPosition.DirectionTo(nextPathPos);
        //
        // // A 50/50 Lerp is a good default starting point for blending.
        // Vector3 finalDirection = desiredVelocity.Lerp(navDirection, 0.5f).Normalized();
        // Velocity = finalDirection * _maxSpeed;
    }

    /// <summary>
    /// Called when the agent reaches the end of its current path.
    /// </summary>
    private void OnTargetReached()
    {
        // Since target reached threshold can let a target "reach" the target position without it actually
        // being there, we should adjust the last calced position for accuracy.
        _lastCalculatedTargetPath = _ownerAgent.GlobalPosition;
        JmoLogger.Debug(this, "[Navigator] Target reached.");
    }

    /// <summary>
    /// Projects a world-space position onto the nearest point on the navigation mesh.
    /// Bridges agent-space coordinates (GlobalPosition) to nav-mesh-space for operations
    /// that require nav-mesh-aligned Y values (e.g., zone center for waypoint sampling).
    /// </summary>
    public virtual Vector3 SnapToNavMesh(Vector3 worldPosition)
    {
        Rid map = GetNavigationMap();
        if (NavigationServer3D.MapGetIterationId(map) < 2)
        {
            return worldPosition;
        }
        return NavigationServer3D.MapGetClosestPoint(map, worldPosition);
    }

    /// <summary>
    /// Returns a random point on the navigation mesh. Used as a zoneless fallback
    /// by waypoint selection strategies that don't have a zone configured.
    /// </summary>
    public Vector3 SampleRandomNavPoint()
    {
        Rid map = GetNavigationMap();
        uint layers = _activeProfile?.NavigationLayers ?? 1;
        return NavigationServer3D.MapGetRandomPoint(map, layers, false);
    }

    #region HELPER_FUNCTIONS

    /// <summary>
    /// Gets the ideal, straight-line direction to the next corner of the current navigation path.
    /// This is used by the steering system as the "goal" direction.
    /// </summary>
    public Vector3 GetIdealDirection()
    {
        if (IsNavigationFinished())
        {
            return Vector3.Zero;
        }

        Vector3 nextPathPos = GetNextPathPosition();
        return _ownerAgent.GlobalPosition.DirectionTo(nextPathPos);
    }

    /// <summary>
    /// Changes the agent's active navigation profile at runtime.
    /// </summary>
    public void SetNavigationProfile(NavigationProfile newProfile)
    {
        _activeProfile = newProfile;
        SetNavigationLayers(_activeProfile.NavigationLayers);
    }

    /// <summary>
    /// Calculates the total length of the current navigation path.
    /// This is from beginning to end, regardless of the agents current position in the path
    /// </summary>
    /// <returns>The path distance in meters, or zero if no path exists.</returns>
    public float GetTotalPathDistance()
    {
        if (IsNavigationFinished()) { return 0f; }

        Vector3[] pathPoints = GetCurrentNavigationPath();
        if (pathPoints.Length < 2) { return 0f; }

        float distance = _ownerAgent.GlobalPosition.DistanceTo(pathPoints[0]);
        for (int i = 0; i < pathPoints.Length - 1; i++)
        {
            distance += pathPoints[i].DistanceTo(pathPoints[i + 1]);
        }
        return distance;
    }

    /// <summary>
    /// Calculates the remaining distance along the current navigation path.
    /// </summary>
    /// <returns>The path distance to the target in meters.</returns>
    public float GetRemainingPathDistance()
    {
        if (IsNavigationFinished()) { return 0f; }

        Vector3[] pathPoints = GetCurrentNavigationPath();
        int currentIndex = GetCurrentNavigationPathIndex();
        if (currentIndex >= pathPoints.Length) { return 0f; }

        float distance = _ownerAgent.GlobalPosition.DistanceTo(pathPoints[currentIndex]);

        for (int i = currentIndex; i < pathPoints.Length - 1; i++)
        {
            distance += pathPoints[i].DistanceTo(pathPoints[i + 1]);
        }
        return distance;
    }

    /// <summary>
    /// Finds the target node from a list that is closest via navigation path distance.
    /// </summary>
    /// <remarks>
    /// This is a synchronous operation and a potentially expensive call.
    /// It may cause frame hitches if the target list is large.
    /// ONLY USE WITH SMALL TARGET LISTS OR DURING NON-REALTIME SCENARIOS.
    /// </remarks>
    /// <param name="targets">A list of potential target nodes.</param>
    /// <param name="optimize">Tells the NavigationServer whether to optimize the path request</param>
    /// <returns>The closest reachable target, or null if none are reachable.</returns>
    public Node3D? FindNearestNavTarget(IEnumerable<Node3D> targets, bool optimize = true)
    {
        Node3D? closestTarget = null;
        float shortestDistance = float.MaxValue;

        foreach (var target in targets)
        {
            // Use the NavigationServer directly for a synchronous path query.
            Vector3[] path = QueryPath(target.GlobalPosition, optimize);

            if (path.Length > 0)
            {
                float distance = CalculatePathLength(path);
                if (distance < shortestDistance)
                {
                    shortestDistance = distance;
                    closestTarget = target;
                }
            }
        }
        return closestTarget;
    }

    private float CalculatePathLength(Vector3[] path)
    {
        float distance = 0f;
        for (int i = 0; i < path.Length - 1; i++)
        {
            distance += path[i].DistanceTo(path[i + 1]);
        }
        return distance;
    }
    #endregion
}
