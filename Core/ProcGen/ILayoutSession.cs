namespace Jmodot.Core.ProcGen;

using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>
///     Where the rooms of one floor sit while the generator builds it. The generator lays each part as it draws it, and
///     draws again where there is no place. A layout without positions lays every graph and knows no place.
/// </summary>
public interface ILayoutSession
{
    /// <summary>
    ///     Lays every room of <paramref name="graphSoFar" /> that has no place yet: all of them, or none. Null when laid.
    ///     Laid rooms keep their places. Each graph must share its node and edge instances with the graphs laid before it.
    ///     The first graph laid (the main path) is searched on the floor's full repair budget, later ones on the trial
    ///     budget.
    /// </summary>
    EmbedFailure? Lay(IFloorGraph graphSoFar);

    /// <summary>The place of a laid room; false while the layout knows none.</summary>
    bool TryGetPlacement(StringName room, out CellPlacement placement);

    /// <summary>False when the layout knows that nothing more can join this door of a room.</summary>
    bool IsDoorClear(StringName room, StringName door);

    /// <summary>
    ///     Shortest corridor length, in floor cells, between a door of one laid room and a door of another; null when
    ///     either room has no place or no corridor joins the two doors.
    /// </summary>
    int? CorridorCells(StringName a, StringName aDoor, StringName b, StringName bDoor);
}
