namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Implementation.ProcGen.Spatial;

/// <summary>
///     SOFT placement bias that favours ports whose outward span continues away from the layout
///     already committed around the anchor: <c>weight = 1 + StraightBonus</c> when the candidate
///     face opposes the anchor's entry face (the straight-through continuation), <c>1 + TurnBonus</c>
///     for a perpendicular (lateral) move, and <c>1</c> (neutral) when the candidate's outward cell
///     would overlap an already-placed footprint — the fold/collision the stage-2 embedder
///     (design-se §4) rejects. A geometrically bad port pick is otherwise only discovered when the
///     WHOLE floor fails to embed and re-rolls, so this keeps bad picks rare instead of absorbing a
///     full-floor re-roll. Stateless per the <see cref="SlotWeight" /> contract (no mutable state
///     beyond the <c>[Export]</c>s). Requires no metrics — the spine pass needs the bias before the
///     metrics snapshot exists. A loop has to turn back to close, so on a loop every door weighs 1.
///     <para>
///         Rooms are where <see cref="IGraphView.TryGetPlacement" /> says, and the new room is placed at the first slide
///         the embedder tries. A room that folds here scores neutral, though a layout might rebind past the fold.
///     </para>
/// </summary>
[GlobalClass, Tool]
public sealed partial class FaceContinuationWeight : SlotWeight
{
    /// <summary>Extra weight for the straight-through continuation (candidate face opposes the anchor's entry face). 0 = neutral.</summary>
    [Export(PropertyHint.Range, "0,32")]
    public int StraightBonus { get; set; } = 8;

    /// <summary>Extra weight for a perpendicular (lateral) move relative to the entry face. 0 = neutral.</summary>
    [Export(PropertyHint.Range, "0,16")]
    public int TurnBonus { get; set; } = 3;

    /// <summary>Reads no metrics, so it also counts on the main path, before the exit is placed.</summary>
    public override bool RequiresMetrics => false;

    public override int Weight(in Placement p, IGraphView g)
    {
        // Only a step beside a room with a size can be scored; the first room and bare graph ports stay even.
        if (p.Part == EdgeProvenanceKind.Loop
            || p.Slot is not PortSlot { Port: ISpatialPort door, Node: var anchor } || anchor.Template is not ISpatialNodeTemplate anchorTemplate
            || p.Entry is not ISpatialPort entry || p.Template is not ISpatialNodeTemplate newTemplate)
        {
            return 1;
        }

        // The entrance has no door it was entered by, so its exits stay even: they set the floor's first direction.
        if (EntryOf(anchor, g) is not ISpatialPort anchorEntry || !g.TryGetPlacement(anchor.Id, out CellPlacement at))
        {
            return 1;
        }

        CellPose? pose = SpatialPoseMath.AbutPose(
            new CellPose(at.OriginCells, at.Yaw), anchorTemplate.FootprintCells, door, entry, newTemplate.FootprintCells);
        if (pose is not { } placed || OverlapsAny(placed, newTemplate, g))
        {
            return 1; // the outward cell folds into the committed layout — embed would reject it
        }

        PortFace outward = SpatialPoseMath.RotateFace(door.Face, at.Yaw);
        PortFace entered = SpatialPoseMath.RotateFace(anchorEntry.Face, at.Yaw);
        if (outward == SpatialPoseMath.Opposite(entered))
        {
            return Math.Max(1, 1 + this.StraightBonus);
        }

        if (outward == entered)
        {
            return 1; // doubles straight back toward the predecessor — the tightest fold
        }

        return Math.Max(1, 1 + this.TurnBonus);
    }

    // A room is reached from its neighbour that was drawn longest ago, so this is its door on that join: a loop's last
    // room is reached from the room it rejoins. Null for the entrance.
    private static IGraphPort? EntryOf(IGraphNode room, IGraphView g)
    {
        foreach (IGraphNode older in g.Nodes)
        {
            if (older.Id == room.Id)
            {
                break;
            }

            foreach (IGraphEdge edge in g.Edges)
            {
                StringName? door = edge.From.Id == older.Id && edge.To.Id == room.Id ? edge.ToPort
                    : edge.To.Id == older.Id && edge.From.Id == room.Id ? edge.FromPort
                    : null;
                if (door != null)
                {
                    return room.Template.Ports.FirstOrDefault(port => port.Name == door);
                }
            }
        }

        return null;
    }

    private static bool OverlapsAny(CellPose pose, ISpatialNodeTemplate template, IGraphView g)
    {
        Vector3I size = SpatialPoseMath.RotateSize(template.FootprintCells, pose.Yaw);
        foreach (IGraphNode room in g.Nodes)
        {
            if (g.TryGetPlacement(room.Id, out CellPlacement other)
                && BoxesIntersect(pose.Origin, size, other.OriginCells, other.SizeCells))
            {
                return true;
            }
        }

        return false;
    }

    private static bool BoxesIntersect(Vector3I aOrigin, Vector3I aSize, Vector3I bOrigin, Vector3I bSize)
        => aOrigin.X < bOrigin.X + bSize.X && bOrigin.X < aOrigin.X + aSize.X
        && aOrigin.Z < bOrigin.Z + bSize.Z && bOrigin.Z < aOrigin.Z + aSize.Z;
}
