namespace Jmodot.Implementation.AI.Navigation.Considerations;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Core.AI.BB;
using Core.AI.Navigation.Considerations;
using Core.Movement;
using BB;

/// <summary>
/// A steering consideration that guides agents toward their assigned formation slot.
/// Members read their slot index from their own blackboard and slot positions from the
/// squad blackboard (via parent chain). The leader (slot 0) can be optionally excluded.
/// </summary>
[GlobalClass, Tool]
public partial class FormationConsideration3D : BaseAIConsideration3D
{
    #region Exported Parameters

    /// <summary>
    /// If true, the member occupying slot 0 is not affected by this consideration — but only while the
    /// squad actually has a designated leader. Leaders drive the formation position rather than follow it;
    /// in a leaderless squad slot 0 is just the centre of the formation and its occupant must still steer.
    /// </summary>
    [ExportGroup("Formation Behavior")]
    [Export]
    private bool _excludeLeader = true;

    /// <summary>
    /// Distance at which the agent is considered "arrived" at the slot.
    /// Within this radius, no steering force is applied.
    /// </summary>
    [Export(PropertyHint.Range, "0.5, 5.0, 0.1")]
    private float _arrivalRadius = 1.5f;

    /// <summary>
    /// Distance at which the pull saturates: at or beyond this the aligned direction scores the full
    /// [0,1] scale, so Weight alone decides how loud this consideration is against its peers. Between
    /// the arrival radius and here the score ramps linearly from 0 to 1.
    /// </summary>
    [Export(PropertyHint.Range, "0.5, 20.0, 0.1")]
    private float _fullPullDistance = 4.0f;

    /// <summary>
    /// Hard cutoff: past this distance the agent is considered lost from formation and this
    /// consideration contributes nothing at all, leaving its steering entirely to its other
    /// considerations (chase, navigation, avoidance).
    /// </summary>
    [Export(PropertyHint.Range, "5.0, 50.0, 1.0")]
    private float _maxInfluenceDistance = 20.0f;

    #endregion

    private const float Epsilon = 0.001f;

    /// <summary>
    /// Calculates scores for each direction based on the agent's assigned formation slot.
    /// </summary>
    protected override Dictionary<Vector3, float> CalculateBaseScores(
        DirectionSet3D directions,
        SteeringDecisionContext3D context3D,
        IBlackboard blackboard,
        AIConsiderationRuntime? runtime)
    {
        var scores = directions.Directions.ToDictionary(dir => dir, _ => 0f);

        if (FindSlotPosition(blackboard) is not { } targetSlotPosition) { return scores; }

        // Calculate direction to assigned slot
        Vector3 agentPosition = context3D.AgentPosition;
        Vector3 toSlot = targetSlotPosition - agentPosition;

        // Flatten for ground-based movement
        toSlot.Y = 0;

        float distanceToSlot = toSlot.Length();

        // Check arrival - no steering needed if we're close enough
        if (distanceToSlot < _arrivalRadius)
        {
            return scores;
        }

        // Past the influence cutoff the member is lost from formation - contribute nothing.
        if (distanceToSlot > _maxInfluenceDistance)
        {
            return scores;
        }

        // Calculate ideal direction
        Vector3 idealDirection = toSlot.Normalized();

        // Band-relative [0,1] ramp: zero at the arrival radius, saturating at _fullPullDistance.
        // Normalising against the influence CEILING instead would fold an absolute distance scale into
        // the magnitude, leaving Weight only nominally in charge of cross-consideration loudness.
        float scoreBase = Mathf.Clamp(
            (distanceToSlot - _arrivalRadius) / Mathf.Max(Epsilon, _fullPullDistance - _arrivalRadius),
            0f, 1f);

        return DirectionScoring.ByAlignment(directions, idealDirection, scale: scoreBase, into: scores);
    }

    /// <summary>The slot, at the agent's own height: the term steers on the ground.</summary>
    protected override Vector3? FindChasedPosition(SteeringDecisionContext3D context3D, IBlackboard blackboard,
        AIConsiderationRuntime? runtime)
        => FindSlotPosition(blackboard) is { } slot ? slot with { Y = context3D.AgentPosition.Y } : null;

    /// <summary>
    /// Where this member belongs in the formation. Null while the squad has no active formation, while this member
    /// holds no slot, and for a leader left out by <see cref="_excludeLeader"/>.
    /// </summary>
    private Vector3? FindSlotPosition(IBlackboard blackboard)
    {
        // The formation lives on the squad scope and the slot index on the agent's own.
        var graph = blackboard.FindParentGraph();
        if (!TryGetFromSquad<bool>(blackboard, graph, BBDataSig.FormationActive, out var isActive) || !isActive) { return null; }
        if (!blackboard.TryGet<int>(BBDataSig.FormationSlotIndex, out var slotIndex) || slotIndex < 0) { return null; }
        if (_excludeLeader && slotIndex == 0 && HasDesignatedLeader(blackboard, graph)) { return null; }

        return TryGetFromSquad<Dictionary<int, Vector3>>(blackboard, graph, BBDataSig.FormationSlotPositions, out var slots)
               && slots != null && slots.TryGetValue(slotIndex, out var position)
            ? position
            : null;
    }

    /// <summary>
    /// True only when the squad scope holds a live leader reference. A leader that was removed is
    /// written back as null, which the Blackboard stores as Variant.Nil and TryGet reports as a MISS —
    /// so both "never designated" and "designated then lost" correctly fall through to false here, and
    /// the leader exclusion cannot re-enable itself on a squad that no longer has a leader.
    /// </summary>
    private static bool HasDesignatedLeader(IBlackboard blackboard, IBlackboardGraph? graph)
        => TryGetFromSquad<Node3D>(blackboard, graph, BBDataSig.FormationLeader, out var leader) && leader != null;

    /// <summary>Reads up the agent's blackboard graph, or its own blackboard when it has none.</summary>
    private static bool TryGetFromSquad<T>(IBlackboard blackboard, IBlackboardGraph? graph, StringName key, out T? value)
        => graph != null ? graph.TryGetUp(key, out value) : blackboard.TryGet(key, out value);
}
