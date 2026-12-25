namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.Shared;

/// <summary>
///     What a floor must still have, in rooms and in doors: the main path with its pins, the pinned rooms' required
///     neighbours and the guaranteed loops. The setup check asks it about a floor with nothing drawn, and every draw of a
///     required pass asks it about the floor as it stands, so no required part can use up what another needs. Door types,
///     placement rules and space on the grid are not counted.
/// </summary>
internal sealed class FloorNeeds
{
    private readonly ISkeletonConfig _config;
    private readonly int _mostDoors;
    private readonly bool _poolHasRouteRoom;
    private readonly long _budgetMax;
    private readonly int _minSeparation;
    private readonly int _maxSeparation;

    internal FloorNeeds(ISkeletonConfig config)
    {
        this._config = config;
        foreach (INodeTemplate room in config.TemplatePool)
        {
            this._mostDoors = Math.Max(this._mostDoors, room.Ports.Count);
        }

        this._poolHasRouteRoom = this._mostDoors >= 2;
        this._budgetMax = config.NodeBudget?.Max ?? int.MaxValue;
        this.LoopsAtLeast = Math.Max(0, config.AlternateRoutes?.GuaranteedCount?.Min ?? 0);
        this.ShortestLoop = Math.Max(1, config.AlternateRoutes?.Length?.Min ?? 1);
        this._minSeparation = config.AlternateRoutes?.MinAnchorSeparation ?? 1;
        this._maxSeparation = config.AlternateRoutes?.MaxAnchorSeparation ?? 0;
    }

    /// <summary>The guaranteed loops every floor must have.</summary>
    internal int LoopsAtLeast { get; }

    /// <summary>The fewest rooms a loop may take.</summary>
    internal int ShortestLoop { get; }

    /// <summary>Every value an authored range allows, in order; <paramref name="whenUnset" /> alone without a range.</summary>
    internal static IEnumerable<int> ValuesOf(IntRange? range, int whenUnset)
    {
        if (range == null)
        {
            return new[] { whenUnset };
        }

        return Enumerable.Range(range.Min, (int)Math.Max((long)range.Max - range.Min, 0L) + 1);
    }

    /// <summary>A floor of this length with nothing drawn and this many guaranteed loops to come.</summary>
    internal FloorSoFar Start(int length, int loops) => new(length, Array.Empty<int>(), 0, loops);

    /// <summary>The fewest rooms a floor with a main path of <paramref name="length" /> rooms has before any extra loop or side path.</summary>
    internal long FewestRooms(int length) => this.RoomsNeeded(this.Start(length, this.LoopsAtLeast), this.PinsAt(length));

    /// <summary>Null when all that must still come fits; otherwise the first thing that does not.</summary>
    internal Shortfall? Missing(in FloorSoFar floor, bool ignoringLocks = false)
    {
        if (floor.Length > this._budgetMax)
        {
            return Shortfall.Rooms;
        }

        Dictionary<int, PinnedPlacement> pins = this.PinsAt(floor.Length);
        int[] spare = this.SpareDoors(floor, pins);
        if (spare.Any(doors => doors < 0))
        {
            return Shortfall.PathDoors;
        }

        if (this.RoomsNeeded(floor, pins) > this._budgetMax)
        {
            return Shortfall.Rooms;
        }

        if (floor.LoopsLeft <= 0)
        {
            return null;
        }

        var locked = new bool[floor.Length];
        foreach ((int index, PinnedPlacement pin) in pins)
        {
            locked[index] = pin.GateExitEdge && !ignoringLocks;
        }

        return this._poolHasRouteRoom && this.CanPlaceLoops(spare, locked, 1, floor.LoopsLeft)
            ? null
            : Shortfall.LoopPlaces;
    }

    /// <summary>
    ///     The fewest doors the next main-path room may have and still leave all that is to come a place; one more than the
    ///     pool's best room when no room will do.
    /// </summary>
    internal int FewestDoors(FloorSoFar floor)
    {
        for (int doors = 0; doors <= this._mostDoors; doors++)
        {
            if (this.Missing(floor with { PathDoors = floor.PathDoors.Append(doors).ToList() }) == null)
            {
                return doors;
            }
        }

        return this._mostDoors + 1;
    }

    /// <summary>
    ///     The pin each main-path index of a floor this long gets. A pin whose index another pin has, or that the path
    ///     does not have, is what <see cref="LengthsThatFit" /> leaves such a length out for.
    /// </summary>
    internal Dictionary<int, PinnedPlacement> PinsAt(int length)
    {
        var map = new Dictionary<int, PinnedPlacement>();
        foreach ((int index, PinnedPlacement pin) in this.PinPlaces(length))
        {
            if (index >= 0 && index < length)
            {
                map[index] = pin;
            }
        }

        return map;
    }

    /// <summary>
    ///     The authored main-path lengths that hold every pin on its own room and everything a floor with
    ///     <see cref="LoopsAtLeast" /> guaranteed loops must have.
    /// </summary>
    internal List<int> LengthsThatFit()
    {
        IntRange? range = this._config.Spine?.Length;

        // Lengths past the budget cannot fit, and an unbounded-looking range would otherwise be walked to its end.
        if (range != null && range.Max > this._budgetMax)
        {
            range = new IntRange { Min = range.Min, Max = (int)Math.Max(this._budgetMax, range.Min) };
        }

        return ValuesOf(range, DefaultLength)
            .Where(value => this.PinsFit(Math.Max(1, value))
                            && this.Missing(this.Start(Math.Max(1, value), this.LoopsAtLeast)) == null)
            .ToList();
    }

    /// <summary>
    ///     Why no authored main-path length works, in the words the setup check and a refused attempt share; null when one
    ///     does.
    /// </summary>
    internal string? NoFloorFault()
    {
        if (this.LengthsThatFit().Count > 0)
        {
            return null;
        }

        IntRange? range = this._config.Spine?.Length;
        int first = Math.Max(1, range?.Min ?? DefaultLength);
        int last = Math.Max(first, range?.Max ?? DefaultLength);

        // Past this many lengths the reasons only repeat: each longer path fails as the last one listed did.
        int shown = (int)Math.Min(last, (long)first + MostLengthsExplained - 1);
        IEnumerable<string> reasons = Enumerable.Range(first, shown - first + 1)
            .GroupBy(this.WhyNot)
            .Select(group => $"at a main-path length of {string.Join(", ", group)}: {group.Key}");
        return $"No floor can be made {string.Join("; ", reasons)}.";
    }

    /// <summary>Why a main path of this length cannot hold the floor, or null when it can.</summary>
    internal string? WhyNot(int length)
    {
        if (this.PinFault(length) is { } pin)
        {
            return pin;
        }

        FloorSoFar floor = this.Start(length, this.LoopsAtLeast);
        return this.Missing(floor) switch
        {
            null => null,
            Shortfall.PathDoors => this.PathDoorsFault(floor),
            Shortfall.Rooms => length > this._budgetMax
                ? $"the path alone is over the room budget of {this._budgetMax}"
                : $"the floor needs {this.RoomsNeeded(floor, this.PinsAt(length))} rooms, over the room budget of {this._budgetMax}",
            _ => this.LoopFault(floor),
        };
    }

    /// <summary>The most main-path lengths a fault or a line of advice goes through.</summary>
    internal const int MostLengthsExplained = 12;

    private const int DefaultLength = 3;

    // The entrance and exit slots, then the listed pins: the order the generator lets a later pin take an index.
    private IEnumerable<(int Index, PinnedPlacement Pin)> PinPlaces(int length)
    {
        SpineSpec? spine = this._config.Spine;
        if (spine?.SourcePin?.AsNodeTemplate != null)
        {
            yield return (0, spine.SourcePin);
        }

        if (length > 0 && spine?.SinkPin?.AsNodeTemplate != null)
        {
            yield return (length - 1, spine.SinkPin);
        }

        foreach (PinnedPlacement pin in this._config.Pins)
        {
            if (pin?.Anchor != null && pin.AsNodeTemplate != null)
            {
                yield return (pin.Anchor.ResolveSpineIndex(this._config, length), pin);
            }
        }
    }

    private bool PinsFit(int length) => this.PinFault(length) == null;

    private string? PinFault(int length)
    {
        var taken = new Dictionary<int, PinnedPlacement>();
        foreach ((int index, PinnedPlacement pin) in this.PinPlaces(length))
        {
            if (index < 0 || index >= length)
            {
                return $"the pin of {Name(pin)} is at index {index}, which that path does not have";
            }

            if (!taken.TryAdd(index, pin))
            {
                return $"the pins of {Name(taken[index])} and {Name(pin)} are both at index {index}";
            }
        }

        return null;
    }

    private static string Name(PinnedPlacement pin) => $"'{pin.AsNodeTemplate?.TemplateId}'";

    // Doors of each main-path room that the path and its required neighbours leave free. An undrawn room counts as its pin,
    // or else as the pool room with the most doors.
    private int[] SpareDoors(in FloorSoFar floor, Dictionary<int, PinnedPlacement> pins)
    {
        var spare = new int[floor.Length];
        for (int i = 0; i < floor.Length; i++)
        {
            pins.TryGetValue(i, out PinnedPlacement? pin);
            int doors = i < floor.PathDoors.Count ? floor.PathDoors[i] : pin?.AsNodeTemplate?.Ports.Count ?? this._mostDoors;
            int onPath = floor.Length == 1 ? 0 : i == 0 || i == floor.Length - 1 ? 1 : 2;
            spare[i] = doors - onPath - (pin?.RequiredNeighborTemplates.Count ?? 0);
        }

        return spare;
    }

    private long RoomsNeeded(in FloorSoFar floor, Dictionary<int, PinnedPlacement> pins)
        => floor.Length
           + pins.Values.Sum(pin => (long)pin.RequiredNeighborTemplates.Count)
           + floor.LoopRooms
           + (Math.Max(0L, floor.LoopsLeft) * this.ShortestLoop);

    // Every way to put the loops down: each takes one spare door at two rooms between the ends, on one side of every locked
    // door and within the separation window. The first room with a door to spare tries each partner, then is left out.
    private bool CanPlaceLoops(int[] spare, bool[] locked, int from, int loops)
    {
        if (loops == 0)
        {
            return true;
        }

        long doorsLeft = 0;
        for (int i = from; i < spare.Length - 1; i++)
        {
            doorsLeft += spare[i];
        }

        if (doorsLeft / 2 < loops)
        {
            return false;
        }

        int x = from;
        while (spare[x] == 0)
        {
            x++;
        }

        for (int y = x + 1; y < spare.Length - 1 && !locked[y - 1]; y++)
        {
            if (this._maxSeparation > 0 && y - x > this._maxSeparation)
            {
                break;
            }

            if (y - x < this._minSeparation || spare[y] == 0)
            {
                continue;
            }

            spare[x]--;
            spare[y]--;
            bool placed = this.CanPlaceLoops(spare, locked, x, loops - 1);
            spare[x]++;
            spare[y]++;
            if (placed)
            {
                return true;
            }
        }

        return this.CanPlaceLoops(spare, locked, x + 1, loops);
    }

    private string PathDoorsFault(in FloorSoFar floor)
    {
        Dictionary<int, PinnedPlacement> pins = this.PinsAt(floor.Length);
        int[] spare = this.SpareDoors(floor, pins);
        int index = Array.FindIndex(spare, doors => doors < 0);
        return pins.TryGetValue(index, out PinnedPlacement? pin)
            ? $"the pin of {Name(pin)} at index {index} has too few doors for the main path and its required neighbours"
            : "no room in the pool has enough doors for the main path";
    }

    private string LoopFault(in FloorSoFar floor)
    {
        string loops = floor.LoopsLeft == 1 ? "the guaranteed loop" : $"the {floor.LoopsLeft} guaranteed loops";
        if (!this._poolHasRouteRoom)
        {
            return $"{loops} cannot be laid, because no room in the pool has the two doors a loop room needs";
        }

        Dictionary<int, PinnedPlacement> pins = this.PinsAt(floor.Length);
        int length = floor.Length;
        if (!this.SpareDoors(floor, pins).Where((_, i) => i > 0 && i < length - 1).Any(doors => doors > 0)
            && floor.Length > 2)
        {
            return $"{loops} cannot start, because no room has a third door to spare: add a room with 3 or more doors";
        }

        if (this.Missing(floor, ignoringLocks: true) == null)
        {
            string locks = string.Join(" and ", pins.Where(p => p.Value.GateExitEdge).OrderBy(p => p.Key)
                .Select(p => $"after {Name(p.Value)} (index {p.Key})"));
            return $"{loops} cannot be laid because of the locked door {locks}; a loop stays on one side of it, and without it they fit";
        }

        return $"the main path is too short for {loops} with ends at least {this._minSeparation} rooms apart";
    }
}

/// <summary>A floor as far as it is drawn.</summary>
/// <param name="Length">Rooms on the main path.</param>
/// <param name="PathDoors">Per main-path room drawn so far, in order: its doors, less those loops took.</param>
/// <param name="LoopRooms">Rooms of loops so far.</param>
/// <param name="LoopsLeft">Guaranteed loops still to be put down.</param>
internal readonly record struct FloorSoFar(int Length, IReadOnlyList<int> PathDoors, int LoopRooms, int LoopsLeft);

/// <summary>What a floor has no place for.</summary>
internal enum Shortfall
{
    /// <summary>A main-path room has too few doors for the path and its required neighbours.</summary>
    PathDoors,

    /// <summary>The rooms that must come are over the room budget.</summary>
    Rooms,

    /// <summary>The guaranteed loops cannot all be put down.</summary>
    LoopPlaces,
}
