namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Implementation.ProcGen.Graph;

/// <summary>One room of the graph being laid out, with its doors and connections.</summary>
internal sealed class NodeInfo
{
    internal NodeInfo(IGraphNode node, ISpatialNodeTemplate template, IReadOnlyList<ISpatialPort> ports, List<IGraphEdge> edges)
    {
        this.Node = node;
        this.Template = template;
        this.Ports = ports;
        this.Edges = edges;
    }

    internal IGraphNode Node { get; }

    internal ISpatialNodeTemplate Template { get; }

    internal IReadOnlyList<ISpatialPort> Ports { get; }

    internal List<IGraphEdge> Edges { get; }

    internal Vector3I Footprint => this.Template.FootprintCells;

    internal static Dictionary<StringName, NodeInfo> BuildAll(IFloorGraph topology)
    {
        var infos = new Dictionary<StringName, NodeInfo>();
        foreach (IGraphNode node in topology.Nodes)
        {
            if (node.Template is not ISpatialNodeTemplate spatial)
            {
                throw new ArgumentException(
                    $"Node '{node.Id}' template '{node.Template.TemplateId}' does not implement ISpatialNodeTemplate.", nameof(topology));
            }

            Vector3I footprint = spatial.FootprintCells;
            if (footprint.X <= 0 || footprint.Y <= 0 || footprint.Z <= 0)
            {
                throw new ArgumentException(
                    $"Node '{node.Id}' template '{node.Template.TemplateId}' has an unbaked footprint {footprint}.", nameof(topology));
            }

            var ports = new List<ISpatialPort>(node.Template.Ports.Count);
            foreach (IGraphPort port in node.Template.Ports)
            {
                if (port is not ISpatialPort spatialPort)
                {
                    throw new ArgumentException(
                        $"Node '{node.Id}' port '{port.Name}' does not implement ISpatialPort.", nameof(topology));
                }

                ports.Add(spatialPort);
            }

            infos[node.Id] = new NodeInfo(node, spatial, ports, new List<IGraphEdge>());
        }

        foreach (IGraphEdge edge in topology.Edges)
        {
            infos[edge.From.Id].Edges.Add(edge);
            infos[edge.To.Id].Edges.Add(edge);
        }

        return infos;
    }

    internal static StringName DeclaredPortOn(IGraphEdge edge, StringName nodeId) =>
        edge.From.Id == nodeId ? edge.FromPort : edge.ToPort;

    // Endpoint-resolution now lives once, on the shared FloorGraphExtensions.NodeAcrossEdge query.
    // Every call site here passes a nodeId that is an endpoint of the edge (edges come from that
    // node's adjacency), so the non-null result is guaranteed.
    internal static StringName OtherEnd(IGraphEdge edge, StringName nodeId)
        => edge.NodeAcrossEdge(nodeId)!.Id;

    internal static ISpatialPort PortByName(NodeInfo info, StringName portName)
    {
        foreach (ISpatialPort port in info.Ports)
        {
            if (port.Name == portName)
            {
                return port;
            }
        }

        throw new ArgumentException($"Node '{info.Node.Id}' has no port named '{portName}'.", nameof(portName));
    }
}
