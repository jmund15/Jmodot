namespace Jmodot.Implementation.ProcGen.Graph;

using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     Paths a layout had no place for. Two paths are the same when their rooms are, because the layout picks the doors
///     inside a loop itself.
/// </summary>
internal sealed class TriedPaths
{
    private readonly List<IReadOnlyList<INodeTemplate>> _paths = new();

    internal void Add(IReadOnlyList<GraphNode> rooms) => this._paths.Add(rooms.Select(room => room.Template).ToList());

    /// <summary>The rooms that, right after <paramref name="rooms" />, would end one of these paths.</summary>
    internal IEnumerable<INodeTemplate> EndsAfter(IReadOnlyList<GraphNode> rooms)
        => this._paths
            .Where(path => path.Count == rooms.Count + 1 && path.SkipLast(1).SequenceEqual(rooms.Select(room => room.Template)))
            .Select(path => path[^1]);
}

/// <summary>A path of several rooms, drawn one after another. The caller puts the whole path to the layout.</summary>
internal sealed class PathDraw
{
    /// <summary>Dead ends one draw may walk back from before it gives up.</summary>
    internal const int StepsPerTry = 64;

    private readonly RoomDraw _draw;
    private readonly PartialGraph _graph;

#if TOOLS
    /// <summary>How many paths have been drawn since the process started.</summary>
    internal static int DrawCountForTest { get; private set; }
#endif

    internal PathDraw(RoomDraw draw, PartialGraph graph)
    {
        this._draw = draw;
        this._graph = graph;
    }

    /// <summary>
    ///     Adds <paramref name="length" /> rooms: the first leaves by one of the doors in <paramref name="from" />, each
    ///     next by an open door of the room before, and the last closes on <paramref name="farDoor" /> when there is one.
    ///     Null, with the graph as it was, when every path not in <paramref name="tried" /> is exhausted or
    ///     <see cref="StepsPerTry" /> dead ends are used up; <paramref name="ranOut" /> is true for the first of the two,
    ///     which no other seed can change. <paramref name="attempt" /> is part of every seed, so each attempt draws other
    ///     rooms.
    /// </summary>
    internal IReadOnlyList<GraphNode>? Draw(
        IReadOnlyList<PortSlot> from, int length, RoomRules rules, EdgeProvenance madeBy, int attempt, TriedPaths tried,
        out bool ranOut, PortSlot? farDoor = null)
    {
        ranOut = false;
#if TOOLS
        DrawCountForTest++;
#endif
        int firstOrdinal = this._draw.Ordinal;
        var rooms = new List<GraphNode>(length);
        var joined = new List<JoinedRoom>(length);

        // Per place: the graph before its room, and the joins not drawn there while the rooms before it stay.
        var before = new List<PartialGraph.GraphCheckpoint> { this._graph.Checkpoint() };
        RefusedJoins RefusedHere() => new(rooms.Count == length - 1 ? tried.EndsAfter(rooms) : null);
        var refused = new List<RefusedJoins> { RefusedHere() };
        int deadEnds = 0;

        while (true)
        {
            int place = rooms.Count;
            bool closing = place == length - 1;
            IReadOnlyList<PortSlot> doors = place == 0 ? from : this._draw.OpenDoors(rooms[^1]);
            this._draw.Ordinal = firstOrdinal + place;
            if (this._draw.Join(
                    doors, rules, madeBy, refused[place], farDoor: closing ? farDoor : null, attempt: attempt) is { } next)
            {
                rooms.Add(next.Room);
                joined.Add(next);
                if (!closing)
                {
                    before.Add(this._graph.Checkpoint());
                    refused.Add(RefusedHere());
                    continue;
                }

                if (farDoor != null)
                {
                    this._graph.Connect(
                        next.Room, this._draw.OpenDoor(next.Room, farDoor.Port)!, (GraphNode)farDoor.Node, farDoor.Port,
                        provenance: madeBy);
                }

                return rooms;
            }

            if (place == 0)
            {
                ranOut = true;
                break;
            }

            // A dead end: the last room is taken back, and it is not joined there that way again.
            before.RemoveAt(place);
            refused.RemoveAt(place);
            int last = rooms.Count - 1;
            this._graph.RollbackTo(before[last]);
            refused[last].Add(joined[last]);
            rooms.RemoveAt(last);
            joined.RemoveAt(last);
            if (++deadEnds > StepsPerTry)
            {
                break;
            }
        }

        this._graph.RollbackTo(before[0]);
        this._draw.Ordinal = firstOrdinal;
        return null;
    }
}
