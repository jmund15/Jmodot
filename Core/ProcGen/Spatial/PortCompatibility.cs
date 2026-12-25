namespace Jmodot.Core.ProcGen.Spatial;

using System;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     The one answer to whether two doors fit: their types match (<see cref="PortTypes.Matches" />) and, when both
///     have a size (<see cref="ISpatialPort" />), they sit at one height and their door-width ranges
///     <c>[MinWidthCells, WidthCells]</c> intersect. A door without a size is judged by its type alone.
/// </summary>
public static class PortCompatibility
{
    public static bool Matches(IGraphPort a, IGraphPort b)
    {
        if (!PortTypes.Matches(a.Type, b.Type))
        {
            return false;
        }

        if (a is not ISpatialPort first || b is not ISpatialPort second)
        {
            return true;
        }

        return first.ElevationCells == second.ElevationCells &&
               CommonWidthRange(first.MinWidthCells, first.WidthCells, second.MinWidthCells, second.WidthCells) != null;
    }

    /// <summary>
    ///     The door widths two ports both admit: from the larger of the two minimums to the smaller of the two widest
    ///     doors. Null when the ranges do not intersect. A returned range can still start below one when a port
    ///     reports no minimum, so a caller that places a door checks <c>Min &gt;= 1</c> itself.
    /// </summary>
    public static (int Min, int Max)? CommonWidthRange(int minA, int widestA, int minB, int widestB)
    {
        int min = Math.Max(minA, minB);
        int max = Math.Min(widestA, widestB);
        return min <= max ? (min, max) : null;
    }
}
