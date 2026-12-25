namespace Jmodot.Implementation.ProcGen.Graph;

using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>The layout of a floor built as a graph alone: every room is laid, and no room has a position.</summary>
internal sealed class OpenLayout : ILayoutSession
{
    internal static readonly OpenLayout Instance = new();

    private OpenLayout()
    {
    }

    public EmbedFailure? Lay(IFloorGraph graphSoFar) => null;

    public bool TryGetPlacement(StringName room, out CellPlacement placement)
    {
        placement = default;
        return false;
    }

    public bool IsDoorClear(StringName room, StringName door) => true;

    public int? CorridorCells(StringName a, StringName aDoor, StringName b, StringName bDoor) => null;
}
