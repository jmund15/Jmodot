namespace Jmodot.Implementation.AI.Navigation;

using Jmodot.Core.Shared.Attributes;
using System.Collections.Generic;
using System.Linq;
using Core.Identification;
using Core.Shared;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.AI.Perception;
using Physics;
using Shared;

/// <summary>
/// Waypoint selection strategy that finds a cover position behind a nearby obstacle,
/// sheltered from a threat position stored on the blackboard. Evaluates obstacles via
/// physics sphere query, computes far-side surface points via ShapeProximityCalculator,
/// verifies line-of-sight occlusion via raycast, and scores candidates by proximity
/// and safety. Falls back to a flee projection if no cover is found.
///
/// Designed for shelter/hide behaviors where the critter seeks a static safe position.
/// Pairs with WaypointSteeringAction (_succeedOnReach=true) in a BT Sequence.
/// </summary>
[GlobalClass, Tool]
public partial class CoverWaypointSelection : WaypointSelectionStrategy, IResourceConfigurationWarnings
{
    private const int MinOverlapResults = 64;

    /// <summary>
    /// Category to query from AIPerceptionManager3D for threat position.
    /// When set, queries perception directly. When null, falls back to BB key.
    /// </summary>
    [Export] private Category? _threatCategory;

    /// <summary>
    /// Blackboard key holding the threat's position, read when there is no category to query. Name it only where
    /// something writes it.
    /// </summary>
    [Export, BBKey] private StringName _threatPositionKey = new("");

    public string[] GetResourceConfigurationWarnings() => _threatCategory == null && _threatPositionKey.IsEmpty
        ? new[] { "No threat source: set Threat Category, or a Threat Position Key that something writes." }
        : System.Array.Empty<string>();

    /// <summary>How far around the creature to look for cover, in metres.</summary>
    [Export(PropertyHint.Range, "5.0, 25.0, 0.5")]
    private float _searchRadius = 12.0f;

    /// <summary>How far behind the obstacle to stand, in metres.</summary>
    [Export(PropertyHint.Range, "0.5, 3.0, 0.1")]
    private float _coverOffset = 1.5f;

    /// <summary>The physics layers that count as cover and block sight.</summary>
    [Export(PropertyHint.Layers3DPhysics)]
    private uint _obstacleMask = 64;

    /// <summary>How far a hiding place may be from walkable ground, in metres. Farther ones are skipped.</summary>
    [Export(PropertyHint.Range, "1.0, 10.0, 0.5")]
    private float _maxSnapDistance = 3.0f;

    /// <summary>The most nearby obstacles considered, nearest first.</summary>
    [Export(PropertyHint.Range, "1, 12, 1")]
    private int _maxObstacles = 8;

    /// <summary>How far to run straight away from the threat when there is no cover, in metres.</summary>
    [Export(PropertyHint.Range, "3.0, 20.0, 0.5")]
    private float _fallbackFleeDistance = 8.0f;

    private static readonly float[] FallbackMultipliers = { 1.0f, 0.75f, 0.5f };

    public override bool TrySelectTarget(
        AINavigator3D nav, WaypointContext context, Queue<Vector3> waypointHistory)
    {
        if (context.Blackboard == null) { return false; }

        Vector3 threatPos;
        if (_threatCategory != null
            && context.Blackboard.TryGet<AIPerceptionManager3D>(BBDataSig.PerceptionComp, out var perception)
            && perception != null)
        {
            var best = perception.GetBestMemoryForCategory(_threatCategory, context.CurrentPosition);
            if (best == null) { return false; }
            threatPos = best.LastKnownPosition;
        }
        else if (!context.Blackboard.TryGet<Vector3>(_threatPositionKey, out threatPos))
        {
            return false;
        }

        Vector3 agentPos = context.CurrentPosition;
        Vector3 toThreat = agentPos - threatPos;
        toThreat.Y = 0;
        if (toThreat.LengthSquared() < 0.0001f) { return false; }

        var obstacles = FindNearbyObstacles(nav, agentPos);
        if (obstacles.Count > 0)
        {
            if (TryFindCoverBehindObstacle(nav, agentPos, threatPos, obstacles))
            { return true; }
        }

        return TryFallbackFlee(nav, agentPos, threatPos);
    }

    internal List<Node3D> FindNearbyObstacles(AINavigator3D nav, Vector3 agentPos)
    {
        var spaceState = (nav.GetParent() as Node3D)?.GetWorld3D()?.DirectSpaceState;
        if (spaceState == null) { return new List<Node3D>(); }

        var sphereShape = new SphereShape3D();
        sphereShape.Radius = _searchRadius;

        var query = new PhysicsShapeQueryParameters3D();
        query.Shape = sphereShape;
        query.Transform = new Transform3D(Basis.Identity, agentPos);
        query.CollisionMask = _obstacleMask;
        query.CollideWithAreas = false;
        query.CollideWithBodies = true;

        // Creatures on the mask take result slots before they are skipped.
        var results = spaceState.IntersectShape(query, Mathf.Max(_maxObstacles * 2, MinOverlapResults));

        var bodies = new List<(Node3D body, float distSq)>();
        foreach (var result in results)
        {
            if (!result.ContainsKey("collider")) { continue; }
            var colliderObj = result["collider"].As<Node3D>();
            if (colliderObj == null || SceneryRay.IsCreature(colliderObj)) { continue; }

            float distSq = agentPos.DistanceSquaredTo(colliderObj.GlobalPosition);
            bodies.Add((colliderObj, distSq));
        }

        return bodies
            .OrderBy(b => b.distSq)
            .Take(_maxObstacles)
            .Select(b => b.body)
            .ToList();
    }

    private bool TryFindCoverBehindObstacle(
        AINavigator3D nav, Vector3 agentPos, Vector3 threatPos, List<Node3D> obstacles)
    {
        Rid map = nav.GetNavigationMap();
        var spaceState = (nav.GetParent() as Node3D)?.GetWorld3D()?.DirectSpaceState;
        if (spaceState == null) { return false; }

        float bestScore = 0f;
        Vector3 bestCandidate = Vector3.Zero;

        foreach (var obstacle in obstacles)
        {
            if (!GodotObject.IsInstanceValid(obstacle)) { continue; }

            Vector3 obstacleCenter = obstacle.GlobalPosition;
            obstacleCenter.Y = 0;

            Vector3 probePoint = ComputeFarSideProbe(obstacleCenter, threatPos, _searchRadius * 0.5f);
            Vector3 farSideSurface = ShapeProximityCalculator.GetClosestSurfacePointOnBody(probePoint, obstacle);
            Vector3 threatDir = obstacleCenter - threatPos;
            threatDir.Y = 0;
            if (threatDir.LengthSquared() < 0.0001f) { continue; }
            threatDir = threatDir.Normalized();

            Vector3 candidate = ComputeCoverPosition(farSideSurface, threatDir, _coverOffset, agentPos.Y);
            Vector3 snapped = NavigationServer3D.MapGetClosestPoint(map, candidate);

            if (snapped.DistanceTo(candidate) > _maxSnapDistance) { continue; }

            bool losBlocked = IsLOSBlocked(spaceState, threatPos, snapped);
            float score = ScoreCoverCandidate(snapped, agentPos, threatPos, losBlocked, _searchRadius);

            if (score > bestScore)
            {
                bestScore = score;
                bestCandidate = snapped;
            }
        }

        if (bestScore <= 0f) { return false; }

        var response = nav.RequestNewNavPath(bestCandidate, overridePathCalcThresh: 0f);
        if (response == NavReqPathResponse.Success)
        {
            JmoLogger.Info(this, $"[Navigator] Cover waypoint selected (score={bestScore:F2}).");
            return true;
        }

        return false;
    }

    internal bool IsLOSBlocked(PhysicsDirectSpaceState3D spaceState, Vector3 from, Vector3 to)
    {
        var rayQuery = PhysicsRayQueryParameters3D.Create(
            new Vector3(from.X, 1f, from.Z),
            new Vector3(to.X, 1f, to.Z),
            _obstacleMask);
        rayQuery.CollideWithAreas = false;
        rayQuery.CollideWithBodies = true;

        using var hit = SceneryRay.Cast(spaceState, rayQuery);
        return hit.Count > 0;
    }

    private bool TryFallbackFlee(AINavigator3D nav, Vector3 agentPos, Vector3 threatPos)
    {
        Vector3 fleeDir = ThreatAwareWaypointSelection.ComputeFleeDirection(agentPos, threatPos);
        if (fleeDir.IsZeroApprox()) { return false; }

        Rid map = nav.GetNavigationMap();

        foreach (float mult in FallbackMultipliers)
        {
            Vector3 projected = ThreatAwareWaypointSelection.ProjectFleePoint(
                agentPos, fleeDir, _fallbackFleeDistance * mult);
            Vector3 snapped = NavigationServer3D.MapGetClosestPoint(map, projected);

            if (snapped.DistanceTo(projected) > _maxSnapDistance) { continue; }

            var response = nav.RequestNewNavPath(snapped, overridePathCalcThresh: 0f);
            if (response == NavReqPathResponse.Success)
            {
                JmoLogger.Warning(this, "No cover found — falling back to flee projection.");
                return true;
            }
        }

        JmoLogger.Warning(this, "Cover + flee fallback both failed.");
        return false;
    }

    internal static Vector3 ComputeCoverPosition(
        Vector3 farSideSurface, Vector3 threatDir, float coverOffset, float agentY)
    {
        var pos = farSideSurface + threatDir * coverOffset;
        pos.Y = agentY;
        return pos;
    }

    internal static float ScoreCoverCandidate(
        Vector3 candidate, Vector3 agentPos, Vector3 threatPos,
        bool losBlocked, float searchRadius)
    {
        if (!losBlocked) { return 0f; }

        float distToAgent = JmoMath.HorizontalDistance(candidate, agentPos);
        float distToThreat = JmoMath.HorizontalDistance(candidate, threatPos);

        float proximityScore = 1f - Mathf.Clamp(distToAgent / searchRadius, 0f, 1f);
        float safetyScore = Mathf.Clamp(distToThreat / searchRadius, 0f, 1f);

        return proximityScore * 0.6f + safetyScore * 0.4f;
    }

    internal static Vector3 ComputeFarSideProbe(
        Vector3 obstacleCenter, Vector3 threatPos, float probeDistance)
    {
        var throughDir = obstacleCenter - threatPos;
        throughDir.Y = 0;
        if (throughDir.LengthSquared() < 0.0001f) { return obstacleCenter; }
        throughDir = throughDir.Normalized();
        return obstacleCenter + throughDir * probeDistance;
    }

    #region Test Helpers
#if TOOLS
    internal float GetSearchRadius() => _searchRadius;
    internal void SetSearchRadius(float value) => _searchRadius = value;
    internal float GetCoverOffset() => _coverOffset;
    internal void SetCoverOffset(float value) => _coverOffset = value;
    internal uint GetObstacleMask() => _obstacleMask;
    internal void SetObstacleMask(uint value) => _obstacleMask = value;
    internal float GetMaxSnapDistance() => _maxSnapDistance;
    internal void SetMaxSnapDistance(float value) => _maxSnapDistance = value;
    internal int GetMaxObstacles() => _maxObstacles;
    internal void SetMaxObstacles(int value) => _maxObstacles = value;
    internal float GetFallbackFleeDistance() => _fallbackFleeDistance;
    internal void SetFallbackFleeDistance(float value) => _fallbackFleeDistance = value;
    internal StringName GetThreatPositionKey() => _threatPositionKey;
    internal void SetThreatPositionKey(StringName key) => _threatPositionKey = key;
    internal void SetThreatCategory(Category? category) => _threatCategory = category;
#endif
    #endregion
}
