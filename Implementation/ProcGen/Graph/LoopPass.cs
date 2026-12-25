namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Core.Shared;
using Jmodot.Implementation.ProcGen.Spatial;

/// <summary>
///     The loops: a second way between two main-path rooms, both between the entrance and the exit and on one side of
///     every locked door. A loop the floor must have and an extra one are laid the same way: the pairs of ends are tried
///     in order, and for each pair whole routes are drawn and put to the layout until one is laid.
/// </summary>
internal sealed class LoopPass
{
    /// <summary>Pairs of ends one loop is tried on; a pair the layout was never asked about does not count.</summary>
    internal const int PairsPerLoop = 5;

    /// <summary>
    ///     Pairs of ends with no route at all that one loop gives up after. Without it, rooms that can open a loop and
    ///     never close one are tried at every pair of the main path.
    /// </summary>
    internal const int RoutelessPairsPerLoop = 5;

    private static int s_triesPerPair = 4;

    private readonly FloorNeeds _needs;
    private readonly SpinePass _mainPath;
    private readonly ISkeletonConfig _config;
    private readonly RoomDraw _draw;
    private readonly PathDraw _paths;
    private readonly PartialGraph _graph;
    private readonly ILayoutSession _layout;
    private readonly FloorDice _dice;
    private readonly int _budgetMax;

    // Every edge of one loop carries its number, so loops that share a room stay apart. Guaranteed and extra loops count on.
    private int _loop;

    // Part of every seed a route is drawn with, so no two tries of a floor draw the same rooms.
    private int _attempt;

    internal LoopPass(
        ISkeletonConfig config, FloorNeeds needs, SpinePass mainPath, RoomDraw draw, PartialGraph graph,
        ILayoutSession layout, FloorDice dice, int budgetMax)
    {
        this._config = config;
        this._needs = needs;
        this._mainPath = mainPath;
        this._draw = draw;
        this._paths = new PathDraw(draw, graph);
        this._graph = graph;
        this._layout = layout;
        this._dice = dice;
        this._budgetMax = budgetMax;
    }

    /// <summary>Route tries per pair of ends. Trades generation time against closure success.</summary>
    internal static int TriesPerPair => s_triesPerPair;

    private IReadOnlyList<GraphNode> PathRooms => this._mainPath.Rooms;

    /// <summary>Lays the loops the floor must have. False leaves why in <paramref name="cause" />.</summary>
    internal bool LayGuaranteed(AlternateRouteSpec spec, out Violation cause)
    {
        cause = default;
        List<int> counts = FloorNeeds.ValuesOf(spec.GuaranteedCount, whenUnset: 0)
            .Where(count => this._needs.Missing(this.FloorNow(count)) == null)
            .ToList();
        int guaranteed = counts.Count > 0 ? this._dice.Among(counts, "guaranteed", "count") : this._needs.LoopsAtLeast;
        for (int loop = 0; loop < guaranteed; loop++)
        {
            if (!this.TryLay(spec, "guaranteed", required: true, guaranteed - loop - 1, out string detail))
            {
                cause = new Violation(ViolationKind.GuaranteedRoutesUnfilled, Severity.Fatal, detail);
                return false;
            }
        }

        return true;
    }

    /// <summary>Lays the extra loops, each only where there is a place for it, and says how many were laid.</summary>
    internal int LayExtra(AlternateRouteSpec spec)
    {
        int count = this._dice.Count(spec.OpportunisticCount, fallback: 0, "opportunistic", "count");
        int laid = 0;
        for (int loop = 0; loop < count; loop++)
        {
            if (this.TryLay(spec, "opportunistic", required: false, loopsAfter: 0, out _))
            {
                laid++;
            }
        }

        return laid;
    }

    private bool TryLay(AlternateRouteSpec spec, string pass, bool required, int loopsAfter, out string failure)
    {
        // A route room is passed through, so it has at least two doors.
        var rules = new RoomRules(pass, spec.EffectiveConstraints, spec.EffectiveWeights, MinDoors: 2);
        var madeBy = new EdgeProvenance(EdgeProvenanceKind.Loop, this._loop);
        List<LoopEnds> eligible = this.EligibleEnds(spec, loopsAfter);
        int pairsTried = 0;
        int routeless = 0;
        int trials = 0;
        foreach (LoopEnds ends in this.InOrder(
            eligible, spec.EffectiveAttachmentWeights, pass, this.ReachCells(spec, required, loopsAfter)))
        {
            if (pairsTried >= PairsPerLoop || routeless >= RoutelessPairsPerLoop)
            {
                break;
            }

            IReadOnlyList<int> lengths = this.Lengths(spec, ends, pass, required, loopsAfter);
            if (lengths.Count == 0)
            {
                continue;
            }

            var tried = new TriedPaths();
            var ranOutLengths = new HashSet<int>();
            int asked = 0;
            for (int i = 0; i < TriesPerPair; i++)
            {
                // Counted also for a try that is passed over, so every later try keeps its seed.
                int attempt = ++this._attempt;
                int length = lengths[i % lengths.Count];
                if (ranOutLengths.Contains(length))
                {
                    continue;
                }

                int ordinal = this._draw.Ordinal;
                PartialGraph.GraphCheckpoint checkpoint = this._graph.Checkpoint();
                IReadOnlyList<GraphNode>? route = this._paths.Draw(
                    new[] { ends.From }, length, rules, madeBy, attempt, tried, out bool ranOut, ends.To);
                if (route == null)
                {
                    if (ranOut)
                    {
                        ranOutLengths.Add(length);
                    }

                    continue;
                }

                asked++;
                if (this._layout.Lay(this._graph.ToFloorGraph()) == null)
                {
                    this._loop++;
                    failure = string.Empty;
                    return true;
                }

                tried.Add(route);
                this._graph.RollbackTo(checkpoint);
                this._draw.Ordinal = ordinal;
            }

            trials += asked;
            pairsTried += asked > 0 ? 1 : 0;
            routeless += asked > 0 ? 0 : 1;
        }

        failure = $"A guaranteed alternate route could not be laid on the frozen spine: {trials} trials over {pairsTried} "
            + $"anchor pairs ({eligible.Count} eligible).";
        return false;
    }

    // Every pair of rooms that may end a loop, in main-path order, each with the fitting doors that have the shortest
    // corridor: both between the entrance and the exit, on one side of every gate, and their distance, counted along the
    // main path, in range.
    private List<LoopEnds> EligibleEnds(AlternateRouteSpec spec, int loopsAfter)
    {
        var eligible = new List<LoopEnds>();
        for (int i = 1; i < this.PathRooms.Count - 1; i++)
        {
            for (int j = i + 1; j < this.PathRooms.Count - 1; j++)
            {
                GraphNode x = this.PathRooms[i];
                GraphNode y = this.PathRooms[j];
                if (!IsAnchorPairEligible(i, j, spec.MinAnchorSeparation, spec.MaxAnchorSeparation)
                    || this.GatesBefore(i) != this.GatesBefore(j)
                    || !this.LeavesPlacesFor(x, y, loopsAfter))
                {
                    continue;
                }

                List<LoopEnds> doors = (
                    from xDoor in this._draw.OpenDoors(x)
                    from yDoor in this._draw.OpenDoors(y)
                    where PortCompatibility.Matches(xDoor.Port, yDoor.Port)
                    select new LoopEnds(
                        xDoor, yDoor, this._layout.CorridorCells(x.Id, xDoor.Port.Name, y.Id, yDoor.Port.Name))).ToList();
                if (doors.Count > 0)
                {
                    eligible.Add(doors.MinBy(ends => ends.Cells ?? int.MaxValue)!);
                }
            }
        }

        return eligible;
    }

    // The order the pairs are tried in. With weights, the pairs a loop can reach are drawn by weight first, so no try is
    // spent on a pair no loop can span; then the shortest corridor first. Where the layout knows no distance, the pairs
    // are drawn, by weight if there is one.
    private IEnumerable<LoopEnds> InOrder(
        List<LoopEnds> eligible, IReadOnlyList<EndpointWeight> weights, string pass, int reachCells)
    {
        List<LoopEnds> known = eligible.Where(ends => ends.Cells != null).OrderBy(ends => ends.Cells).ToList();
        List<LoopEnds> weighed = weights.Count == 0
            ? new List<LoopEnds>()
            : known.Where(ends => ends.Cells <= reachCells).ToList();
        foreach (LoopEnds ends in this.Drawn(weighed, weights, pass))
        {
            yield return ends;
        }

        foreach (LoopEnds ends in known.Except(weighed))
        {
            yield return ends;
        }

        foreach (LoopEnds ends in this.Drawn(eligible.Where(ends => ends.Cells == null).ToList(), weights, pass))
        {
            yield return ends;
        }
    }

    // The corridor the longest loop that fits spans with its rooms alone.
    private int ReachCells(AlternateRouteSpec spec, bool required, int loopsAfter)
        => this.FittingLengths(spec, required, this.FloorNow(loopsAfter)).DefaultIfEmpty(0).Max() * this.RouteStrideCells();

    // The lengths a loop may take: a loop the floor must have leaves what is still to come its place, an extra one stays
    // in the room budget. A length that does not fit is skipped, never shortened.
    private List<int> FittingLengths(AlternateRouteSpec spec, bool required, FloorSoFar now)
        => FloorNeeds.ValuesOf(spec.Length, whenUnset: 1)
            .Where(length => length >= 1 && (required
                ? this._needs.Missing(now with { SideRooms = now.SideRooms + length }) == null
                : this._graph.NodeCount + length <= this._budgetMax))
            .ToList();

    private IEnumerable<LoopEnds> Drawn(List<LoopEnds> pairs, IReadOnlyList<EndpointWeight> weights, string pass)
    {
        if (pairs.Count == 0)
        {
            yield break;
        }

        IRng rng = this._dice.Stream(pass, "anchors", this._loop.ToString());
        List<(LoopEnds Item, long Weight)> left = pairs.Select(ends => (ends, this.EndpointWeightProduct(ends, weights))).ToList();
        while (left.Count > 0)
        {
            LoopEnds next = WeightedPick.Pick(left, rng.GetRndLong(WeightedPick.TotalWeight(left)));
            left.RemoveAll(choice => choice.Item == next);
            yield return next;
        }
    }

    // Metrics are live here: the main path has both ends before any loop, so rules that read them count.
    private long EndpointWeightProduct(LoopEnds ends, IReadOnlyList<EndpointWeight> weights)
    {
        long product = 1;
        foreach (EndpointWeight weight in weights)
        {
            product *= weight.Weight(ends.From.AnchorNode, EndpointRole.Divergence, this._graph);
            product *= weight.Weight(ends.To.AnchorNode, EndpointRole.Rejoin, this._graph);
        }

        // WeightedPick rejects a zero total, and a neutral weight is 1.
        return Math.Max(1L, product);
    }

    // The lengths this loop may take, in the order the tries take them: the one whose rooms best span the gap first; with
    // no distance known the seed draws the order.
    private IReadOnlyList<int> Lengths(AlternateRouteSpec spec, LoopEnds ends, string pass, bool required, int loopsAfter)
    {
        List<int> fitting = this.FittingLengths(
            spec, required, this.FloorNow(loopsAfter, ends.From.AnchorNode, ends.To.AnchorNode));
        if (ends.Cells is { } gap)
        {
            return RouteLengthsByGap(fitting, gap, this.RouteStrideCells());
        }

        this._dice.Stream(pass, "lengths", this._loop.ToString(), ends.From.Id.ToString(), ends.To.Id.ToString())
            .Shuffle(fitting);
        return fitting;
    }

    // The floor as it stands: each main-path room with the doors no loop has taken, less one for each end named, and the
    // rooms of loops so far.
    private FloorSoFar FloorNow(int loopsLeft, params IGraphNode[] ends)
    {
        List<int> doors = this.PathRooms
            .Select(room => room.Template.Ports.Count
                - this._graph.Edges.Count(edge => edge.Provenance.Kind == EdgeProvenanceKind.Loop
                    && (edge.From.Id == room.Id || edge.To.Id == room.Id))
                - ends.Count(end => end.Id == room.Id))
            .ToList();
        int neighbors = this._mainPath.Pins.Values.Sum(pin => pin.RequiredNeighborTemplates.Count);
        return new FloorSoFar(doors.Count, doors, this._graph.NodeCount - doors.Count - neighbors, loopsLeft);
    }

    // Whether the shortest loop between x and y still leaves the guaranteed loops after it a place.
    private bool LeavesPlacesFor(GraphNode x, GraphNode y, int loopsAfter)
    {
        if (loopsAfter <= 0)
        {
            return true;
        }

        FloorSoFar now = this.FloorNow(loopsAfter, x, y);
        return this._needs.Missing(now with { SideRooms = now.SideRooms + this._needs.ShortestLoop }) == null;
    }

    // The gated main-path edges between the entrance and this room. A loop whose ends differ here walks around a gate.
    private int GatesBefore(int index) => this._mainPath.Pins.Count(pin => pin.Key < index && pin.Value.GateExitEdge);

    // The lower median of the through distances of the rooms a route may hold: a typical room's centre-to-centre run. 0
    // when no room has a size, which leaves the length order ascending.
    private int RouteStrideCells()
    {
        List<int> distances = this._config.TemplatePool
            .Where(room => room.Ports.Count >= 2)
            .OfType<ISpatialNodeTemplate>()
            .Select(room => TemplateGeometry.ThroughDistanceCells(
                room.FootprintCells, room.Ports.OfType<ISpatialPort>().ToList()))
            .OrderBy(distance => distance)
            .ToList();
        return distances.Count == 0 ? 0 : distances[(distances.Count - 1) / 2];
    }

    /// <summary>
    ///     Whether a pair of main-path distances <paramref name="dx" /> and <paramref name="dy" /> may end a loop: the first
    ///     precedes the second by at least <paramref name="minSep" />, and by at most <paramref name="maxSep" /> where that
    ///     is above 0, so a route can span the gap.
    /// </summary>
    internal static bool IsAnchorPairEligible(int dx, int dy, int minSep, int maxSep)
        => dx + minSep <= dy && (maxSep <= 0 || dy - dx <= maxSep);

    /// <summary>
    ///     Orders <paramref name="fitting" /> route lengths by how near <c>length * strideCells</c> is to
    ///     <paramref name="gapCells" />, nearest first, a tie going to the shorter length. As given when the gap is unknown
    ///     or the stride is not positive.
    /// </summary>
    internal static IReadOnlyList<int> RouteLengthsByGap(IReadOnlyList<int> fitting, int? gapCells, int strideCells)
    {
        if (gapCells is not { } gap || strideCells <= 0)
        {
            return fitting;
        }

        return fitting
            .OrderBy(length => Math.Abs((length * strideCells) - gap))
            .ThenBy(length => length)
            .ToList();
    }

    #region Test Helpers
#if TOOLS
    /// <summary>
    ///     Sets <see cref="TriesPerPair" />. Every caller restores the value it read, in a <c>finally</c>, so one test's or
    ///     sweep cell's limit never leaks into the next.
    /// </summary>
    internal static void SetTriesPerPairForTest(int value) => s_triesPerPair = value;

    internal static bool HasCompatibleOpenPortPair(INodeTemplate x, INodeTemplate y, Func<StringName, bool> isPortOpen)
        => x.Ports.Where(a => isPortOpen(a.Name))
            .Any(a => y.Ports.Any(b => isPortOpen(b.Name) && PortCompatibility.Matches(a, b)));
#endif
    #endregion

    // The two doors a loop joins, and the corridor between them in cells where the layout knows it.
    private sealed record LoopEnds(PortSlot From, PortSlot To, int? Cells);
}
