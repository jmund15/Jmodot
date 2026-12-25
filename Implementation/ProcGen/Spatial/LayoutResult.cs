namespace Jmodot.Implementation.ProcGen.Spatial;

using System.Collections.Generic;
using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>The published layout of a finished search, shifted to start at zero.</summary>
internal static class LayoutResult
{
    internal static FloorEmbedResult From(IFloorGraph topology, Dictionary<StringName, NodeInfo> infos, SearchState state)
    {
        (Vector3I min, Vector3I _) = state.CurrentBounds(null);
        var layout = new Dictionary<StringName, CellPlacement>();
        foreach ((StringName id, CellPose pose) in state.Poses)
        {
            NodeInfo info = infos[id];
            layout[id] = new CellPlacement(pose.Origin - min, pose.Yaw, SpatialPoseMath.RotateSize(info.Footprint, pose.Yaw));
        }

        var doorways = new List<DoorwayPose>(topology.Edges.Count);
        var connectors = new List<ConnectorRealization>();
        foreach (IGraphEdge edge in topology.Edges)
        {
            (StringName fromPort, PortOpening fromOpening, StringName toPort, PortOpening _) = state.EdgeBindings[edge];
            NodeInfo fromInfo = infos[edge.From.Id];
            CellPose normalizedPose = new(state.Poses[edge.From.Id].Origin - min, state.Poses[edge.From.Id].Yaw);
            WorldPort fromWorld = SpatialPoseMath.WindowOf(normalizedPose, fromInfo.Footprint, NodeInfo.PortByName(fromInfo, fromPort), fromOpening);
            doorways.Add(SpatialPoseMath.DeriveDoorway(edge.From.Id, edge.To.Id, fromPort, toPort, fromWorld));

            if (!state.PendingRealizations.TryGetValue(edge, out ConnectorPath connector))
            {
                continue;
            }

            var placements = new List<CellPlacement>(connector.Boxes.Count);
            foreach ((Vector3I origin, Vector3I size) in connector.Boxes)
            {
                placements.Add(new CellPlacement(origin - min, YawQuadrant.Yaw0, size));
            }

            connectors.Add(new ConnectorRealization(edge.From.Id, edge.To.Id, fromPort, toPort, placements, connector.LengthCells));
        }

        return FloorEmbedResult.Success(layout, doorways, connectors);
    }
}
