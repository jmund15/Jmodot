namespace Jmodot.Implementation.ProcGen.Spatial;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>An accepted corridor: its boxes and its length in cells. Between facing doors the length counts the gap, so
/// only touching doors are zero there; every other shape is measured junction to junction, and is zero when two
/// perpendicular doors open onto one square; a junction being the square of the
/// corridor's width where it starts, turns or ends.</summary>
internal readonly record struct ConnectorPath(IReadOnlyList<(Vector3I Origin, Vector3I Size)> Boxes, int LengthCells);

/// <summary>How two door faces face each other; decides which corridor families the solver offers between them.</summary>
internal enum DoorRelation
{
    /// <summary>Same axis, opposite faces, pointing at each other.</summary>
    Facing,

    /// <summary>Same axis, opposite faces, pointing away from each other.</summary>
    BackToBack,

    /// <summary>Same axis, same face direction.</summary>
    SameDirection,

    /// <summary>Perpendicular axes, the faces pointing toward the other door's line.</summary>
    CornerFacing,

    /// <summary>Perpendicular axes, at least one face pointing away from the other door.</summary>
    CornerAway,
}

/// <summary>Deterministic axis-aligned connector-path search used when a loop edge cannot abut directly.</summary>
internal static class ConnectorSolver
{
    private readonly record struct Path(IReadOnlyList<(Vector3I Origin, Vector3I Size)> Boxes, int Length, int FirstCorner);

    /// <summary>The door relation of two ports, as <see cref="EnumeratePaths" /> branches on it.</summary>
    internal static DoorRelation Relate(WorldPort from, WorldPort to)
    {
        if (Axis(from.Face) != Axis(to.Face))
        {
            // Each door's anchor along the wall is the other's distance ahead, so both are read from the junction
            // squares: the wall cells alone lean toward +X and +Z.
            return FacesTowardEachOther(JunctionOutside(from), JunctionOutside(to))
                ? DoorRelation.CornerFacing
                : DoorRelation.CornerAway;
        }

        if (Sign(from.Face) == Sign(to.Face))
        {
            return DoorRelation.SameDirection;
        }

        return FacesTowardEachOther(from, to) ? DoorRelation.Facing : DoorRelation.BackToBack;
    }

    /// <summary>
    ///     Length, as <see cref="ConnectorPath" /> states it, of the shortest corridor between two doors, ignoring other
    ///     rooms, obstacles and the cap. Zero when the doors abut (one anchor, opposite faces) or two perpendicular doors
    ///     open onto one square. Null when either face is not cardinal, the ports
    ///     differ in width or level,
    ///     or no family <paramref name="policy" /> offers joins them: under <see cref="ConnectorPolicy.Closable" /> a
    ///     back-to-back pair has none, exactly as in <see cref="Solve" />. Also null when the shortest corridor is longer
    ///     than <paramref name="maxCells" />; a caller that only asks whether a corridor fits a cap passes it, so a far
    ///     pair costs no path enumeration.
    /// </summary>
    internal static int? EstimateBridgeCells(WorldPort from, WorldPort to, ConnectorPolicy policy, int maxCells = int.MaxValue)
    {
        if (!IsCardinal(from.Face) || !IsCardinal(to.Face))
        {
            return null;
        }

        if (from.WidthCells <= 0 || from.WidthCells != to.WidthCells || from.AnchorCells.Y != to.AnchorCells.Y)
        {
            return null;
        }

        if (Axis(from.Face) == Axis(to.Face) && Sign(from.Face) != Sign(to.Face) && from.AnchorCells == to.AnchorCells)
        {
            return 0;
        }

        // No path is shorter than the gap and shift between facing doors, or than the run between any other pair's
        // junction squares.
        bool facing = Relate(from, to) == DoorRelation.Facing;
        Vector3I start = facing ? from.AnchorCells : JunctionOutside(from).AnchorCells;
        Vector3I end = facing ? to.AnchorCells : JunctionOutside(to).AnchorCells;
        int distance = Math.Abs(start.X - end.X) + Math.Abs(start.Z - end.Z);
        if (distance > maxCells)
        {
            return null;
        }

        int width = from.WidthCells;
        int bound = width + distance;
        int? shortest = null;
        foreach (Path path in EnumeratePaths(from, to, width, bound, policy))
        {
            if (FoldsOnItself(path.Boxes))
            {
                continue;
            }

            if (!shortest.HasValue || path.Length < shortest.Value)
            {
                shortest = path.Length;
            }

            if (shortest == distance)
            {
                break;
            }
        }

        return shortest <= maxCells ? shortest : null;
    }

    /// <summary>
    ///     Finds the first collision-free corridor path between two world ports, or null when none fits or either
    ///     port face is not cardinal.
    ///     The result carries the accepted path's length, as <see cref="ConnectorPath" /> states it, which <paramref name="maxLengthCells" /> bounds.
    ///     <paramref name="policy" /> gates exactly one path family: the BACK-TO-BACK wrap-around, offered
    ///     only under <see cref="ConnectorPolicy.ClosableWraparound" />. Every other family — including the
    ///     wrap that joins two ports facing the SAME direction — is offered under
    ///     <see cref="ConnectorPolicy.Closable" /> as well. Callers pass
    ///     <see cref="ConnectorPolicy.AbutmentOnly" /> nowhere — that policy is expected to short-circuit
    ///     before reaching the solver at all.
    /// </summary>
    internal static ConnectorPath? Solve(
        WorldPort from,
        WorldPort to,
        OccupancyIndex committed,
        IReadOnlyList<(Vector3I Origin, Vector3I Size)> candidateLocalObstacles,
        Vector3I envelopeSize,
        int maxLengthCells,
        ConnectorPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(committed);
        ArgumentNullException.ThrowIfNull(candidateLocalObstacles);
        if (!IsCardinal(from.Face) || !IsCardinal(to.Face))
        {
            return null;
        }

        if (from.WidthCells <= 0 || from.WidthCells != to.WidthCells || from.AnchorCells.Y != to.AnchorCells.Y ||
            envelopeSize.X <= 0 || envelopeSize.Y <= 0 || envelopeSize.Z <= 0 || maxLengthCells < 0)
        {
            return null;
        }

        int width = from.WidthCells;
        foreach (Path path in EnumeratePaths(from, to, width, maxLengthCells, policy))
        {
            if (path.Length > maxLengthCells || FoldsOnItself(path.Boxes) || !FitsEnvelope(path.Boxes, candidateLocalObstacles, envelopeSize))
            {
                continue;
            }

            if (IsClear(path.Boxes, committed, candidateLocalObstacles))
            {
                return new ConnectorPath(path.Boxes, path.Length);
            }
        }

        return null;
    }

    private static IEnumerable<Path> EnumeratePaths(
        WorldPort from,
        WorldPort to,
        int width,
        int maxLength,
        ConnectorPolicy policy)
    {
        // Every path below runs between junction squares; only the straight run is laid from the wall lines, its gap
        // being possibly narrower than a square.
        DoorRelation relation = Relate(from, to);
        WorldPort fromDoor = from;
        WorldPort toDoor = to;
        from = JunctionOutside(from);
        to = JunctionOutside(to);
        if (relation == DoorRelation.Facing)
        {
            if (SameTangent(from, to, width))
            {
                yield return StraightPath(fromDoor, toDoor, width);
            }

            // Between facing doors the run from square to square is one width short of the gap.
            foreach (Path path in ZPaths(from, to, width))
            {
                yield return path with { Length = path.Length + width };
            }

            yield break;
        }

        if (relation == DoorRelation.BackToBack)
        {
            // Back-to-back ports can only join by wrapping a corridor all the way around behind one
            // room. That ring commits a large contiguous span the later placements cannot reuse, so
            // it is opt-in: on a tight envelope it closes this loop and starves the rest.
            if (policy != ConnectorPolicy.ClosableWraparound)
            {
                yield break;
            }

            foreach (Path path in WrapPaths(from, to, width, maxLength))
            {
                yield return path;
            }

            yield break;
        }

        if (relation == DoorRelation.SameDirection)
        {
            foreach (Path path in UPaths(from, to, width, maxLength))
            {
                yield return path;
            }

            foreach (Path path in WrapPaths(from, to, width, maxLength))
            {
                yield return path;
            }

            yield break;
        }

        if (relation == DoorRelation.CornerFacing)
        {
            Path? l = LPath(from, to, width);
            if (l.HasValue)
            {
                yield return l.Value;
            }

            Path? lAtB = LPathAtB(from, to, width);
            if (lAtB.HasValue)
            {
                yield return lAtB.Value;
            }

            foreach (Path path in LDetourPaths(from, to, width, maxLength))
            {
                yield return path;
            }

            yield break;
        }

        foreach (Path path in AroundCornerPaths(from, to, width, maxLength))
        {
            yield return path;
        }

        // A door may open onto the side of a lane, so a plain L can still join the pair. One that runs behind either
        // doorway is inside a room whatever surrounds it, and the estimate must not offer it.
        foreach (Path? path in new[] { LPath(from, to, width), LPathAtB(from, to, width) })
        {
            if (path.HasValue && !RunsBehind(path.Value.Boxes, fromDoor) && !RunsBehind(path.Value.Boxes, toDoor))
            {
                yield return path.Value;
            }
        }
    }

    private static bool RunsBehind(IReadOnlyList<(Vector3I Origin, Vector3I Size)> boxes, WorldPort door)
    {
        Vector3I size = Axis(door.Face) == 0 ? new Vector3I(1, 1, door.WidthCells) : new Vector3I(door.WidthCells, 1, 1);
        Vector3I origin = Sign(door.Face) > 0
            ? SetAxis(door.AnchorCells, Axis(door.Face), AxisValue(door.AnchorCells, Axis(door.Face)) - 1)
            : door.AnchorCells;
        return boxes.Any(box => Intersects(box.Origin, box.Size, origin, size));
    }

    // The width×width square just outside a door, named by its lowest corner, which is what every path point is. On −X
    // and −Z that corner lies a full width out from the wall line.
    private static WorldPort JunctionOutside(WorldPort door)
        => door with { AnchorCells = door.AnchorCells + SpatialPoseMath.OutsideStep(door.Face) * door.WidthCells };

    private static Path StraightPath(WorldPort fromDoor, WorldPort toDoor, int width)
    {
        int axis = Axis(fromDoor.Face);
        int start = AxisValue(fromDoor.AnchorCells, axis);
        int end = AxisValue(toDoor.AnchorCells, axis);
        int gap = Math.Abs(end - start);
        Vector3I size = axis == 0 ? new Vector3I(gap, 1, width) : new Vector3I(width, 1, gap);
        return new Path(new[] { (SetAxis(fromDoor.AnchorCells, axis, Math.Min(start, end)), size) }, gap, 0);
    }

    private static Path? LPath(WorldPort from, WorldPort to, int width)
    {
        int fromAxis = Axis(from.Face);
        Vector3I corner = fromAxis == 0
            ? new Vector3I(to.AnchorCells.X, from.AnchorCells.Y, from.AnchorCells.Z)
            : new Vector3I(from.AnchorCells.X, from.AnchorCells.Y, to.AnchorCells.Z);
        Vector3I[] points = { from.AnchorCells, corner, to.AnchorCells };
        List<(Vector3I Origin, Vector3I Size)> boxes = BuildBoxes(points, width);

        // Two doors that open onto one square have no leg to sweep; the square is the whole corridor.
        if (boxes.Count == 0)
        {
            boxes.Add((from.AnchorCells, new Vector3I(width, 1, width)));
        }

        return new Path(boxes, PolylineLength(points), FirstCornerDistance(from.AnchorCells, corner, fromAxis));
    }

    private static Path? LPathAtB(WorldPort from, WorldPort to, int width)
    {
        int fromAxis = Axis(from.Face);
        Vector3I corner = fromAxis == 0
            ? new Vector3I(from.AnchorCells.X, from.AnchorCells.Y, to.AnchorCells.Z)
            : new Vector3I(to.AnchorCells.X, from.AnchorCells.Y, from.AnchorCells.Z);
        Vector3I[] points = { from.AnchorCells, corner, to.AnchorCells };
        List<(Vector3I Origin, Vector3I Size)> boxes = BuildBoxes(points, width);
        return boxes.Count == 0 ? null : new Path(boxes, PolylineLength(points), 0);
    }

    private static IEnumerable<Path> WrapPaths(WorldPort from, WorldPort to, int width, int maxLength)
    {
        int axis = Axis(from.Face);
        int tangent = TangentAxis(from.Face);
        int exit = AxisValue(from.AnchorCells, axis) + Sign(from.Face) * width;
        int entry = AxisValue(to.AnchorCells, axis) + Sign(to.Face) * width;
        int lane = TangentValue(from.AnchorCells, tangent);

        // The crossing lane must clear the departure corridor, so the nearest usable
        // offset is one full corridor width off the port's own tangent coordinate.
        for (int offset = width; offset <= maxLength; offset++)
        {
            foreach (int sign in new[] { -1, 1 })
            {
                int laneCoordinate = lane + sign * offset;
                Vector3I exitPoint = SetAxis(from.AnchorCells, axis, exit);
                Vector3I laneStart = SetTangent(exitPoint, tangent, laneCoordinate);
                Vector3I laneEnd = SetAxis(SetTangent(to.AnchorCells, tangent, laneCoordinate), axis, entry);
                Vector3I entryPoint = SetAxis(to.AnchorCells, axis, entry);
                Vector3I[] points =
                {
                    from.AnchorCells, exitPoint, laneStart, laneEnd, entryPoint, to.AnchorCells,
                };
                List<(Vector3I Origin, Vector3I Size)> boxes = BuildBoxes(points, width);
                if (boxes.Count > 0)
                {
                    yield return new Path(boxes, PolylineLength(points), width);
                }
            }
        }
    }

    private static IEnumerable<Path> LDetourPaths(WorldPort from, WorldPort to, int width, int maxLength)
    {
        int fromAxis = Axis(from.Face);
        int elbow = AxisValue(to.AnchorCells, fromAxis);
        int direction = Sign(from.Face);
        for (int offset = 1; offset <= maxLength; offset++)
        {
            foreach (int sign in new[] { -1, 1 })
            {
                Path? path = PerpendicularDetour(from, to, width, elbow + sign * direction * offset, offset);
                if (path.HasValue)
                {
                    yield return path.Value;
                }
            }
        }
    }

    private static IEnumerable<Path> AroundCornerPaths(WorldPort from, WorldPort to, int width, int maxLength)
    {
        int fromAxis = Axis(from.Face);
        int start = AxisValue(from.AnchorCells, fromAxis);
        int direction = Sign(from.Face);
        for (int offset = 1; offset <= maxLength; offset++)
        {
            Path? path = PerpendicularDetour(from, to, width, start + direction * offset, offset);
            if (path.HasValue)
            {
                yield return path.Value;
            }
        }
    }

    private static Path? PerpendicularDetour(WorldPort from, WorldPort to, int width, int corner, int approachOffset)
    {
        int fromAxis = Axis(from.Face);
        int toAxis = Axis(to.Face);
        if (Math.Sign(corner - AxisValue(from.AnchorCells, fromAxis)) != Sign(from.Face))
        {
            return null;
        }

        int approach = AxisValue(to.AnchorCells, toAxis) + Sign(to.Face) * approachOffset;
        Vector3I first = SetAxis(from.AnchorCells, fromAxis, corner);
        Vector3I second = SetAxis(first, toAxis, approach);
        Vector3I third = SetAxis(second, fromAxis, AxisValue(to.AnchorCells, fromAxis));
        Vector3I[] points = { from.AnchorCells, first, second, third, to.AnchorCells };
        List<(Vector3I Origin, Vector3I Size)> boxes = BuildBoxes(points, width);
        return boxes.Count == 0 ? null : new Path(boxes, PolylineLength(points), approachOffset);
    }

    private static IEnumerable<Path> ZPaths(WorldPort from, WorldPort to, int width)
    {
        int axis = Axis(from.Face);
        int tangent = TangentAxis(from.Face);
        int start = AxisValue(from.AnchorCells, axis);
        int end = AxisValue(to.AnchorCells, axis);
        int direction = Sign(from.Face);

        // How far the far door's square lies ahead of the near one's; at zero both doors open onto one crossing lane,
        // and under zero the gap is narrower than a lane.
        int run = (end - start) * direction;
        if (run < 0)
        {
            yield break;
        }

        // The turn at the near door comes last, so it only serves a pair no other turn joins.
        for (int step = 1; step <= run + 1; step++)
        {
            int offset = step % (run + 1);
            int turn = start + direction * offset;
            Vector3I firstCorner = SetAxis(from.AnchorCells, axis, turn);
            Vector3I[] points =
            {
                from.AnchorCells, firstCorner, SetAxis(to.AnchorCells, axis, turn), to.AnchorCells,
            };
            List<(Vector3I Origin, Vector3I Size)> boxes = BuildBoxes(points, width);
            if (boxes.Count == 0)
            {
                continue;
            }

            yield return new Path(boxes, PolylineLength(points), offset);
        }

        if (!SameTangent(from, to, width))
        {
            yield break;
        }

        int turnPoint = start + direction;
        int endpointTurn = end - direction;
        foreach (int side in new[] { 1, -1 })
        {
            int detourTangent = TangentValue(from.AnchorCells, tangent) + side;
            Vector3I first = SetAxis(from.AnchorCells, axis, turnPoint);
            Vector3I firstDetour = SetAxis(SetTangent(from.AnchorCells, tangent, detourTangent), axis, turnPoint);
            Vector3I secondDetour = SetAxis(SetTangent(to.AnchorCells, tangent, detourTangent), axis, endpointTurn);
            Vector3I secondDrop = SetTangent(secondDetour, tangent, TangentValue(to.AnchorCells, tangent));
            Vector3I[] detourPoints =
            {
                from.AnchorCells, first, firstDetour, secondDetour, secondDrop, to.AnchorCells,
            };
            List<(Vector3I Origin, Vector3I Size)> detour = BuildBoxes(detourPoints, width);
            if (detour.Count > 0)
            {
                yield return new Path(detour, PolylineLength(detourPoints), 1);
            }
        }
    }

    private static IEnumerable<Path> UPaths(WorldPort from, WorldPort to, int width, int maxLength)
    {
        int axis = Axis(from.Face);
        int tangent = TangentAxis(from.Face);
        int direction = Sign(from.Face);
        int aAxis = AxisValue(from.AnchorCells, axis);
        int bAxis = AxisValue(to.AnchorCells, axis);
        int aTangent = TangentValue(from.AnchorCells, tangent);
        int bTangent = TangentValue(to.AnchorCells, tangent);
        if (aTangent == bTangent)
        {
            yield break;
        }

        // The crossing lane runs one cell beyond the farther door's square, or failing that straight through it.
        int farthest = direction > 0 ? Math.Max(aAxis, bAxis) : Math.Min(aAxis, bAxis);
        for (int beyond = 1; beyond >= 0; beyond--)
        {
            int outside = farthest + (direction * beyond);
            Vector3I firstCorner = SetAxis(from.AnchorCells, axis, outside);
            Vector3I secondCorner = SetAxis(to.AnchorCells, axis, outside);
            Vector3I[] points = { from.AnchorCells, firstCorner, secondCorner, to.AnchorCells };
            List<(Vector3I Origin, Vector3I Size)> boxes = BuildBoxes(points, width);
            if (boxes.Count > 0)
            {
                yield return new Path(boxes, PolylineLength(points), Math.Abs(outside - aAxis));
            }
        }
    }

    /// <summary>
    ///     Turns an axis-aligned polyline of junction points into one box per non-degenerate leg: the width×width square
    ///     at a point, swept to the next. Legs whose endpoints coincide are dropped. Both legs at a turn run through all
    ///     of its square, so the bend's outer corner is covered; the renderer dedupes the double cover and
    ///     ConnectorGridGeometry.RegionBoxes trims it onto the earlier segment.
    /// </summary>
    private static List<(Vector3I Origin, Vector3I Size)> BuildBoxes(IReadOnlyList<Vector3I> points, int width)
    {
        var boxes = new List<(Vector3I Origin, Vector3I Size)>(points.Count);
        for (int i = 1; i < points.Count; i++)
        {
            Vector3I start = points[i - 1];
            Vector3I end = points[i];
            if (start.X == end.X && start.Z == end.Z)
            {
                continue;
            }

            var origin = new Vector3I(Math.Min(start.X, end.X), start.Y, Math.Min(start.Z, end.Z));
            var size = new Vector3I(Math.Abs(end.X - start.X) + width, 1, Math.Abs(end.Z - start.Z) + width);
            boxes.Add((origin, size));
        }

        return boxes;
    }

    private static bool IsClear(
        IReadOnlyList<(Vector3I Origin, Vector3I Size)> boxes,
        OccupancyIndex committed,
        IReadOnlyList<(Vector3I Origin, Vector3I Size)> local)
    {
        for (int i = 0; i < boxes.Count; i++)
        {
            (Vector3I origin, Vector3I size) = boxes[i];
            if (committed.Overlaps(origin, size))
            {
                return false;
            }

            foreach ((Vector3I localOrigin, Vector3I localSize) in local)
            {
                if (Intersects(origin, size, localOrigin, localSize))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // U legs whose tangent gap is under the corridor width intersect while clearing every external obstacle.
    // Adjacent segments are exempt: they legitimately double-cover the shared corner block.
    private static bool FoldsOnItself(IReadOnlyList<(Vector3I Origin, Vector3I Size)> boxes)
    {
        for (int i = 0; i < boxes.Count; i++)
        {
            for (int j = 0; j < i - 1; j++)
            {
                if (Intersects(boxes[i].Origin, boxes[i].Size, boxes[j].Origin, boxes[j].Size))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool FitsEnvelope(
        IReadOnlyList<(Vector3I Origin, Vector3I Size)> boxes,
        IReadOnlyList<(Vector3I Origin, Vector3I Size)> local,
        Vector3I envelope)
    {
        var all = boxes.Concat(local).ToList();
        if (all.Count == 0)
        {
            return false;
        }

        Vector3I min = all[0].Origin;
        Vector3I max = all[0].Origin + all[0].Size;
        foreach ((Vector3I origin, Vector3I size) in all.Skip(1))
        {
            min = new Vector3I(Math.Min(min.X, origin.X), Math.Min(min.Y, origin.Y), Math.Min(min.Z, origin.Z));
            Vector3I end = origin + size;
            max = new Vector3I(Math.Max(max.X, end.X), Math.Max(max.Y, end.Y), Math.Max(max.Z, end.Z));
        }

        Vector3I span = max - min;
        return span.X <= envelope.X && span.Y <= envelope.Y && span.Z <= envelope.Z;
    }

    private static bool Intersects(Vector3I aOrigin, Vector3I aSize, Vector3I bOrigin, Vector3I bSize)
        => aOrigin.X < bOrigin.X + bSize.X && bOrigin.X < aOrigin.X + aSize.X
            && aOrigin.Y < bOrigin.Y + bSize.Y && bOrigin.Y < aOrigin.Y + aSize.Y
            && aOrigin.Z < bOrigin.Z + bSize.Z && bOrigin.Z < aOrigin.Z + aSize.Z;

    // Measured on the polyline rather than the emitted boxes: a box carries its junction corner
    // blocks, so summing box extents would charge every bend twice against the length cap.
    private static int PolylineLength(IReadOnlyList<Vector3I> points)
    {
        int length = 0;
        for (int i = 1; i < points.Count; i++)
        {
            length += Math.Abs(points[i].X - points[i - 1].X) + Math.Abs(points[i].Z - points[i - 1].Z);
        }

        return length;
    }

    private static int FirstCornerDistance(Vector3I from, Vector3I corner, int axis)
        => axis == 0 ? Math.Abs(corner.X - from.X) : Math.Abs(corner.Z - from.Z);

    private static bool FacesTowardEachOther(WorldPort from, WorldPort to)
    {
        int axisFrom = Axis(from.Face);
        int axisTo = Axis(to.Face);
        // Between perpendicular doors, level counts as ahead: one door then opens onto the side of the other's lane.
        if (axisFrom == axisTo)
        {
            int delta = AxisValue(to.AnchorCells, axisFrom) - AxisValue(from.AnchorCells, axisFrom);
            return delta != 0 && Math.Sign(delta) == Sign(from.Face) && Math.Sign(-delta) == Sign(to.Face);
        }

        int deltaFrom = AxisValue(to.AnchorCells, axisFrom) - AxisValue(from.AnchorCells, axisFrom);
        int deltaTo = AxisValue(from.AnchorCells, axisTo) - AxisValue(to.AnchorCells, axisTo);
        return deltaFrom * Sign(from.Face) >= 0 && deltaTo * Sign(to.Face) >= 0;
    }

    private static bool SameTangent(WorldPort from, WorldPort to, int width)
    {
        int tangent = TangentAxis(from.Face);
        return TangentValue(from.AnchorCells, tangent) == TangentValue(to.AnchorCells, tangent) &&
            from.WidthCells == width && to.WidthCells == width;
    }

    private static bool IsCardinal(PortFace face)
        => face is PortFace.XPos or PortFace.XNeg or PortFace.ZPos or PortFace.ZNeg;

    private static int Axis(PortFace face) => face is PortFace.XPos or PortFace.XNeg ? 0 : 1;

    private static int TangentAxis(PortFace face) => Axis(face) == 0 ? 1 : 0;

    private static int Sign(PortFace face) => face is PortFace.XPos or PortFace.ZPos ? 1 : -1;

    private static int AxisValue(Vector3I value, int axis) => axis == 0 ? value.X : value.Z;

    private static int TangentValue(Vector3I value, int axis) => axis == 0 ? value.X : value.Z;

    private static Vector3I SetAxis(Vector3I value, int axis, int coordinate)
        => axis == 0 ? new Vector3I(coordinate, value.Y, value.Z) : new Vector3I(value.X, value.Y, coordinate);

    private static Vector3I SetTangent(Vector3I value, int axis, int coordinate)
        => axis == 0 ? new Vector3I(coordinate, value.Y, value.Z) : new Vector3I(value.X, value.Y, coordinate);
}
