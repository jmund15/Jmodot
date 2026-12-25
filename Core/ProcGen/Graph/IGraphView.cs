namespace Jmodot.Core.ProcGen.Graph;

using System.Collections.Generic;
using Godot;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>The floor graph as drawn so far, as a placement rule reads it. A rule cannot change it.</summary>
public interface IGraphView
{
    /// <summary>The rooms so far, in the order they joined.</summary>
    IReadOnlyList<IGraphNode> Nodes { get; }

    /// <summary>The joins so far, in the order made.</summary>
    IReadOnlyList<IGraphEdge> Edges { get; }

    /// <summary>The entrance, or null before the first room.</summary>
    IGraphNode? Source { get; }

    /// <summary>The exit, or null until the main path is drawn.</summary>
    IGraphNode? Sink { get; }

    /// <summary>Distances and the critical path; false until the exit is placed.</summary>
    bool TryGetMetrics(out IGraphMetrics metrics);

    /// <summary>
    ///     Where a room sits: the layout's place when it has one, else a guess made when the room joined, from the room
    ///     it joined, with the entrance at the origin. False only for a room with no size, or one not in the graph.
    /// </summary>
    bool TryGetPlacement(StringName room, out CellPlacement placement);
}
