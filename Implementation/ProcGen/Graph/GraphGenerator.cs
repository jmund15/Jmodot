namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;

/// <summary>
///     The constructive floor-graph generator (P3a.6, realizer-free since P3b.3, single-attempt
///     since P3b.5): turns an <see cref="ISkeletonConfig" /> + ONE floor seed into a deterministic,
///     gate-aware Source→Sink topology. A static utility —
///     every draw derives a distinct seeded sub-stream from the floor seed, so the whole algorithm
///     is RNG-free at the boundary and re-runnable byte-for-byte.
///     <para>
///         Stage 1 of the two-stage pipeline (design-se §1): this pass is pure topology — geometry
///         embedding is the holistic embedder's job (stage 2). <see cref="FloorPipeline"/> is the ONE
///         re-roll owner: it derives the per-attempt floor seed, and every failure returned here is one
///         another draw may not have.
///     </para>
/// </summary>
internal static class GraphGenerator
{
    // ASCII unit separator — the same id-delimiter discipline PartialGraph / CandidateSlot use, so node
    // id segments can never be forged by id content.
    internal const char Sep = (char)0x1F;

    // Default RNG factory: allocates a JmoRng per derived seed only when INVOKED (a lambda, not a
    // pre-constructed instance), so it never runs Godot's native StringName..cctor at type-load and
    // stays safe for pure-Logic call paths. An injected factory lets a future engine-free RNG swap in.
    private static readonly Func<int, IRng> DefaultRngFactory = seed => new JmoRng(seed);

    public static GraphGenerationResult GenerateSingle(
        ISkeletonConfig config, int floorSeed, Func<int, IRng>? rngFactory = null, ILayoutSession? layout = null)
    {
        if (config == null)
        {
            throw new ArgumentNullException(nameof(config));
        }

        var needs = new FloorNeeds(config);
        List<int> lengths = needs.LengthsThatFit();
        if (lengths.Count == 0)
        {
            return GenState.Failure(new Violation(ViolationKind.SpineInfeasible, Severity.Fatal, needs.NoFloorFault()!));
        }

        var state = new GenState(
            config, needs, lengths, floorSeed, rngFactory ?? DefaultRngFactory, layout ?? OpenLayout.Instance);
        return state.BuildFloor(out var cause)
            ? state.ToResult(succeeded: true)
            : GenState.Failure(cause);
    }

    /// <summary>
    ///     Stable role-preference ordering: templates whose <see cref="INodeTemplate.Role" /> equals
    ///     <paramref name="preferred" /> come first, original pool order preserved within each group
    ///     (.NET <c>OrderBy</c> is a stable sort). Gives a pass's preferred role draw-order priority
    ///     (which cumulative-weight bucket a roll lands in) without disturbing determinism. Exposed
    ///     for direct unit testing of the sort.
    /// </summary>
    internal static IReadOnlyList<INodeTemplate> OrderByRolePreference(
        IReadOnlyList<INodeTemplate> templates, TemplateRole preferred)
        => templates.OrderBy(t => t.Role == preferred ? 0 : 1).ToList();

    /// <summary>
    ///     Whether a divergence/rejoin anchor pair at spine source-distances <paramref name="dx" /> (X)
    ///     and <paramref name="dy" /> (Y) is an eligible loop anchor. Lower bound: X must precede Y by at
    ///     least <paramref name="minSep" /> (<c>dx + minSep &lt;= dy</c>, implying X ≺ Y and non-degeneracy).
    ///     Upper bound: the separation must not exceed <paramref name="maxSep" /> so the route can SPAN the
    ///     gap and close on the grid — <paramref name="maxSep" /> &lt;= 0 disables the upper bound (unbounded).
    /// </summary>
    internal static bool IsAnchorPairEligible(int dx, int dy, int minSep, int maxSep)
        => dx + minSep <= dy && (maxSep <= 0 || dy - dx <= maxSep);

#if TOOLS
    #region Test Helpers
    internal static bool HasCompatibleOpenPortPair(INodeTemplate x, INodeTemplate y, Func<StringName, bool> isPortOpen)
        => FittingDoorPairs(x.Ports, y.Ports, port => isPortOpen(port.Name), port => isPortOpen(port.Name)).Any();
    #endregion
#endif

    // Every open door of one room beside every open door of the other that fits it, in template order.
    private static IEnumerable<(IGraphPort X, IGraphPort Y)> FittingDoorPairs(
        IReadOnlyList<IGraphPort> xPorts,
        IReadOnlyList<IGraphPort> yPorts,
        Func<IGraphPort, bool> isXPortOpen,
        Func<IGraphPort, bool> isYPortOpen)
        => from xPort in xPorts
           where isXPortOpen(xPort)
           from yPort in yPorts
           where isYPortOpen(yPort) && PortCompatibility.Matches(xPort, yPort)
           select (xPort, yPort);

    /// <summary>
    ///     Adjusts a drawn route length so the resulting loop CYCLE has an EVEN edge count and can close
    ///     on the integer grid. A loop's cycle edges = route-side (<c>routeLen + 1</c>) + spine-side
    ///     (<paramref name="anchorDistance" />); each room step is an odd 3-cell move, so closure requires
    ///     that sum be even — i.e. <c>routeLen ≡ (1 + anchorDistance) mod 2</c>. An odd cycle is provably
    ///     un-embeddable (NoBinding every seed), so a route drawn with the wrong parity is nudged to the
    ///     nearest in-range value of the required parity (+1 then −1). Returns the drawn length unchanged
    ///     when <paramref name="min" />..<paramref name="max" /> holds no value of that parity.
    /// </summary>
    internal static int AdjustRouteLengthForClosure(int drawnLength, int anchorDistance, int min, int max)
    {
        int requiredParity = (1 + anchorDistance) % 2;
        if ((((drawnLength % 2) + 2) % 2) == requiredParity)
        {
            return drawnLength;
        }

        if (drawnLength + 1 <= max)
        {
            return drawnLength + 1;
        }

        if (drawnLength - 1 >= min)
        {
            return drawnLength - 1;
        }

        return drawnLength;
    }

    /// <summary>
    ///     How many eligible anchor pairs the composer tries per guaranteed loop (nearest first). Each pair
    ///     gets its own trial budget, so one hard pair cannot starve the rest.
    /// </summary>
    internal const int RouteCompositionPairs = 5;

    /// <summary>
    ///     How many sequences <c>CommitRoute</c> may reject (port types that do not chain, or a placement rule) per trial of
    ///     <see cref="RouteCompositionCeiling" /> before the composer ends an anchor pair. A rejection spends no trial, so
    ///     without this bound an authored pool or <c>Length.Max</c> could walk an unbounded enumeration.
    /// </summary>
    internal const int RouteScanPerTrial = 64;

    // Placement rules thin the rooms a route may hold, so one trial per pair re-rolls whole floors far more often.
    private static int s_routeCompositionCeiling = 4;

    /// <summary>
    ///     Hard ceiling on the failed trials the composer spends per anchor pair. The per-pair budget is
    ///     <c>min(sequence count, ceiling)</c>, so a small template pool spends less and a large one stops
    ///     here. Trades generation time against closure success.
    /// </summary>
    internal static int RouteCompositionCeiling => s_routeCompositionCeiling;

    /// <summary>
    ///     Enumerates the route room sequences the composer trials, from <paramref name="ordered" /> (the
    ///     seeded order of the admissible templates). Lengths are visited in the order given; within a
    ///     length the FIRST room varies fastest (mixed radix, position 0 least significant), so a small
    ///     budget still tries every first room. Each yielded list is a fresh copy the caller may keep.
    /// </summary>
    internal static IEnumerable<IReadOnlyList<INodeTemplate>> RouteSequences(
        IReadOnlyList<INodeTemplate> ordered, IReadOnlyList<int> lengths)
        => RouteSequences(ordered, ordered, ordered, lengths);

    /// <summary>
    ///     <see cref="RouteSequences(IReadOnlyList{INodeTemplate}, IReadOnlyList{int})" /> with the end rooms drawn
    ///     from their own lists: the first from <paramref name="openers" />, the last from
    ///     <paramref name="closers" />, those between from <paramref name="ordered" />. A one-room route takes the
    ///     openers that are also closers.
    /// </summary>
    internal static IEnumerable<IReadOnlyList<INodeTemplate>> RouteSequences(
        IReadOnlyList<INodeTemplate> openers, IReadOnlyList<INodeTemplate> ordered, IReadOnlyList<INodeTemplate> closers,
        IReadOnlyList<int> lengths)
    {
        foreach (int length in lengths)
        {
            if (length < 1)
            {
                continue;
            }

            IReadOnlyList<IReadOnlyList<INodeTemplate>> slots = RouteSlots(openers, ordered, closers, length);
            long count = SequenceCount(slots);
            for (long index = 0; index < count; index++)
            {
                var sequence = new INodeTemplate[length];
                long rest = index;
                for (int position = 0; position < length; position++)
                {
                    int n = slots[position].Count;
                    sequence[position] = slots[position][(int)(rest % n)];
                    rest /= n;
                }

                yield return sequence;
            }
        }
    }

    // The rooms each position of a route of this length may hold.
    private static IReadOnlyList<IReadOnlyList<INodeTemplate>> RouteSlots(
        IReadOnlyList<INodeTemplate> openers, IReadOnlyList<INodeTemplate> ordered, IReadOnlyList<INodeTemplate> closers,
        int length)
    {
        if (length == 1)
        {
            return new[] { openers.Where(closers.Contains).ToList() };
        }

        var slots = new IReadOnlyList<INodeTemplate>[length];
        Array.Fill(slots, ordered);
        slots[0] = openers;
        slots[length - 1] = closers;
        return slots;
    }

    /// <summary>
    ///     Orders <paramref name="fitting" /> route lengths by how near <c>length * strideCells</c> is to
    ///     <paramref name="gapCells" />, nearest first, a tie going to the shorter length. Ascending when the gap is
    ///     unknown or the stride is not positive.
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

    // The product of the slot sizes, saturating at long.MaxValue so a pathological pool or length cannot overflow a
    // budget sum. An empty slot makes it 0.
    private static long SequenceCount(IReadOnlyList<IReadOnlyList<INodeTemplate>> slots)
    {
        long count = 1;
        foreach (IReadOnlyList<INodeTemplate> slot in slots)
        {
            if (slot.Count == 0)
            {
                return 0;
            }

            if (count > long.MaxValue / slot.Count)
            {
                return long.MaxValue;
            }

            count *= slot.Count;
        }

        return count;
    }

    #region Test Helpers
#if TOOLS
    /// <summary>
    ///     Sets <see cref="RouteCompositionCeiling" />. Every caller restores the value it read, in a
    ///     <c>finally</c>, so one test's or sweep cell's ceiling never leaks into the next.
    /// </summary>
    internal static void SetRouteCompositionCeilingForTest(int value) => s_routeCompositionCeiling = value;
#endif
    #endregion

    /// <summary>
    ///     One floor-build attempt's mutable working set: the builder, the tentatively-reserved
    ///     anchor ports, and the accumulated soft warnings. Re-created per attempt so a re-roll
    ///     starts from a clean graph.
    /// </summary>
    private sealed class GenState
    {
        private readonly ISkeletonConfig _config;
        private readonly int _floorSeed;
        private readonly Func<int, IRng> _rngFactory;

        // Where the rooms sit: every part is laid as it is drawn, so only parts with a place stay.
        private readonly ILayoutSession _layout;

        private readonly PartialGraph _g;
        private readonly List<Violation> _warnings = new();
        private readonly HashSet<string> _anchorReservedPorts = new();

        // The one way a room joins the floor, and the node ordinal every pass shares.
        private readonly RoomDraw _draw;

        // Loop routes may only anchor on the main path's rooms (BlockExtractor's tree-path invariant: the non-Loop
        // skeleton must connect every pair of route anchors).
        private readonly SpinePass _mainPath;

        // Monotonic loop-route ordinal — captured once per LayRouteBetween call and stamped on every edge
        // that route commits, so distinct routes get distinct ordinals and shared-anchor rings stay
        // disambiguated. One counter threads BOTH loop passes (guaranteed + opportunistic) — a per-pass
        // restart would collide (Loop, 0). Distinct from the node ordinal, which counts per-placement attempts.
        private int _routeOrdinal;

        // What the floor must still have, and the main-path lengths that can hold it; both fixed for the attempt.
        private readonly FloorNeeds _needs;
        private readonly IReadOnlyList<int> _lengths;

        public GenState(
            ISkeletonConfig config, FloorNeeds needs, IReadOnlyList<int> lengths, int floorSeed,
            Func<int, IRng> rngFactory, ILayoutSession layout)
        {
            this._config = config;
            this._needs = needs;
            this._lengths = lengths;
            this._floorSeed = floorSeed;
            this._rngFactory = rngFactory;
            this._layout = layout;
            this._g = new PartialGraph(layout);
            this._draw = new RoomDraw(config, this._g, floorSeed, rngFactory);
            this._mainPath = new SpinePass(config, needs, this._draw, this._g);
        }

        private IReadOnlyList<GraphNode> SpineRooms => this._mainPath.Rooms;

        private IReadOnlyDictionary<int, PinnedPlacement> Pins => this._mainPath.Pins;

        private int BudgetMax => this._config.NodeBudget?.Max ?? int.MaxValue;

        public bool BuildFloor(out Violation cause)
        {
            int length = Math.Max(1, this.DrawAmong(this._lengths, passKey: "spine", tag: "length"));
            if (!this._mainPath.Lay(length, out cause))
            {
                return false;
            }

            // The whole main path is laid at once. Without a place for it no decoration can be laid, so the attempt
            // ends here with the layout's cause rather than spending trials to report GuaranteedRoutesUnfilled.
            if (this._layout.Lay(this._g.ToFloorGraph()) is { } failure)
            {
                cause = EmbedFailureMapping.ToViolation(failure.Cause, failure.RoomId);
                return false;
            }

            // Required set-piece flanks attach before any decoration pass can consume the pinned
            // room's spare doors — loops and branches then plan around the committed neighbors.
            if (!new PinnedNeighborPass(this._draw, this._g, this._layout, this.BudgetMax).Attach(this._mainPath, out cause))
            {
                return false;
            }

            if (!this.LayGuaranteedLoops(out cause))
            {
                return false; // a guaranteed loop could not be laid — re-roll
            }

            this.LayOpportunisticRoutes();
            this.LayBranches();

            int budgetMin = this._config.NodeBudget?.Min ?? 0;
            if (this._g.NodeCount < budgetMin)
            {
                this.Warn(new Violation(
                    ViolationKind.BudgetUnfilled, Severity.Warning,
                    $"Floor laid {this._g.NodeCount} nodes, under NodeBudget.Min ({budgetMin})."));
            }

            return true;
        }

        // ── Guaranteed loops (backbone co-planning) ─────────────────────────

        private bool LayGuaranteedLoops(out Violation cause)
        {
            cause = default;
            AlternateRouteSpec? spec = this._config.AlternateRoutes;
            if (spec == null)
            {
                return true;
            }

            List<int> counts = FloorNeeds.ValuesOf(spec.GuaranteedCount, whenUnset: 0)
                .Where(count => this._needs.Missing(this.FloorNow(count)) == null)
                .ToList();
            int guaranteed = counts.Count > 0 ? this.DrawAmong(counts, "guaranteed", "count") : this._needs.LoopsAtLeast;
            if (guaranteed <= 0)
            {
                return true;
            }

            int minSep = spec.MinAnchorSeparation;

            // With positions: place each guaranteed loop on the first geometrically-fitting anchor pair,
            // retrying pairs WITHIN this attempt — a single ill-fitting pair becomes a cheap local
            // rejection instead of a whole-floor re-roll.
            if (this._layout is not OpenLayout)
            {
                return this.LayGuaranteedLoopsValidated(spec, guaranteed, minSep, out cause);
            }

            List<AnchorPair> pairs = this.PickAnchorPairs(
                "guaranteed", guaranteed, minSep, spec.MaxAnchorSeparation, spec.EffectiveAttachmentWeights, required: true);

            for (int i = 0; i < pairs.Count; i++)
            {
                if (!this.LayRouteBetween(pairs[i], spec, "guaranteed", requiredAfter: pairs.Count - i - 1))
                {
                    cause = new Violation(
                        ViolationKind.GuaranteedRoutesUnfilled, Severity.Fatal,
                        "A guaranteed alternate route could not be laid.");
                    return false;
                }
            }

            if (pairs.Count < guaranteed)
            {
                // Guaranteed is a HARD promise: fewer eligible anchor pairs than requested fails the
                // floor so the pipeline re-rolls, rather than shipping a topology that silently under-
                // delivers the authored loop count. The backbone-feasibility Validate gate guards the
                // authored config; a sampled short or spare-port-poor spine still under-fills here.
                cause = new Violation(
                    ViolationKind.GuaranteedRoutesUnfilled, Severity.Fatal,
                    $"Laid {pairs.Count} of {guaranteed} guaranteed loops — no eligible anchor pair for the rest.");
                return false;
            }

            return true;
        }

        // With positions: lay each guaranteed loop on the first candidate anchor pair whose route closes
        // on the FROZEN spine, retrying pairs within this attempt. Only a loop that NO eligible pair can
        // satisfy forces a re-roll (genuine frozen-spine infeasibility).
        private bool LayGuaranteedLoopsValidated(AlternateRouteSpec spec, int guaranteed, int minSep, out Violation cause)
        {
            cause = default;
            for (int loop = 0; loop < guaranteed; loop++)
            {
                if (!this.TryLayValidatedLoop(spec, minSep, "guaranteed", guaranteed - loop - 1, out string failureDetail))
                {
                    cause = new Violation(ViolationKind.GuaranteedRoutesUnfilled, Severity.Fatal, failureDetail);
                    return false;
                }
            }

            return true;
        }

        // Composes the loop's route on the nearest eligible anchor pairs, GEOMETRY-FIRST (smallest real grid
        // gap first, including the spine-folds-back-near-itself case a graph-distance proxy misses). Each
        // pair gets its own trial budget; a pair whose every trial fails is fully rolled back and releases
        // its reserved ports, so the next pair starts clean. On failure the detail names what was spent.
        private bool TryLayValidatedLoop(
            AlternateRouteSpec spec, int minSep, string passKey, int loopsAfter, out string failureDetail)
        {
            failureDetail = string.Empty;
            // Each pair of rooms keeps its fitting doors with the shortest corridor; unknown distances sort last.
            List<AnchorPair> eligible = this.EnumerateEligiblePairs(minSep, spec.MaxAnchorSeparation)
                .Where(rooms => this.LeavesPlacesFor(rooms.X, rooms.Y, loopsAfter, this._needs.ShortestLoop))
                .Select(rooms => this.FittingDoorPairs(rooms.X, rooms.Y)
                    .Select(doors => (
                        Pair: new AnchorPair(rooms.X, doors.X, rooms.Y, doors.Y),
                        Cells: this._layout.CorridorCells(rooms.X.Id, doors.X.Name, rooms.Y.Id, doors.Y.Name) ?? int.MaxValue))
                    .MinBy(candidate => candidate.Cells))
                .OrderBy(candidate => candidate.Cells)
                .Select(candidate => candidate.Pair)
                .ToList();

            int pairsTried = 0;
            int trialsSpent = 0;
            long sequencesScanned = 0;
            foreach (AnchorPair pair in eligible)
            {
                if (pairsTried >= RouteCompositionPairs)
                {
                    break;
                }

                (List<INodeTemplate> openers, List<INodeTemplate> closers) = this.RouteEnds(pair, spec.EffectiveConstraints);
                if (openers.Count == 0 || closers.Count == 0)
                {
                    continue; // no room may sit at one end, so the pair has no route and takes none of the tries
                }

                pairsTried++;
                this._anchorReservedPorts.Add(PortKey(pair.X.Id, pair.XPort.Name));
                this._anchorReservedPorts.Add(PortKey(pair.Y.Id, pair.YPort.Name));

                bool laid = this.ComposeRoute(pair, openers, closers, spec, passKey, loopsAfter, out int spent, out long rejected);
                trialsSpent += spent;
                sequencesScanned += spent + rejected;
                if (laid)
                {
                    return true;
                }

                this._anchorReservedPorts.Remove(PortKey(pair.X.Id, pair.XPort.Name));
                this._anchorReservedPorts.Remove(PortKey(pair.Y.Id, pair.YPort.Name));
            }

            failureDetail =
                $"A guaranteed alternate route could not be laid on the frozen spine: {trialsSpent} trials over {pairsTried} anchor pairs ({eligible.Count} eligible); " +
                $"{sequencesScanned} sequences scanned, {sequencesScanned - trialsSpent} rejected by port chaining or a placement rule before a trial.";
            return false;
        }

        // The pool's templates able to pass a route through (entry + exit), in pool order. Chaining by port
        // type is CommitRoute's job, so no entry-type filter applies here.
        private List<INodeTemplate> RouteAlphabet()
            => this._config.TemplatePool.Where(t => t.Ports.Count >= 2).ToList();

        // The rooms that may open the pair's route (entered from X's door and admitted beside X) and those that may close
        // it (admitted beside Y). Judged on the graph as it stands, which is what CommitRoute sees at Y: a route not yet
        // joined to Y changes nothing a rule reads there.
        private (List<INodeTemplate> Openers, List<INodeTemplate> Closers) RouteEnds(
            AnchorPair pair, IReadOnlyList<SlotConstraint> constraints)
        {
            List<INodeTemplate> alphabet = this.RouteAlphabet();
            var openers = alphabet
                .Where(t => RoomDraw.FirstFittingPort(t, pair.XPort) is { } entry
                    && this._draw.PassesConstraints(
                        new Placement(new PortSlot(pair.X, pair.XPort), entry, t, EdgeProvenanceKind.Loop), constraints))
                .ToList();
            var closers = alphabet
                .Where(t => RoomDraw.FirstFittingPort(t, pair.YPort) is { } entry
                    && this._draw.PassesConstraints(
                        new Placement(new PortSlot(pair.Y, pair.YPort), entry, t, EdgeProvenanceKind.Loop), constraints))
                .ToList();
            return (openers, closers);
        }

        // The lengths a required loop may take: those after which all that is still to come fits. A length that does not
        // fit is skipped, never shortened.
        private List<int> FittingRouteLengths(AlternateRouteSpec spec, int loopsAfter, int roomsAfter = 0)
        {
            int min = Math.Max(spec.Length?.Min ?? 1, 1);
            int max = spec.Length?.Max ?? 1;
            FloorSoFar now = this.FloorNow(loopsAfter);
            var lengths = new List<int>();
            for (int length = min; length <= max; length++)
            {
                if (this._needs.Missing(now with { SideRooms = now.SideRooms + length + roomsAfter }) == null)
                {
                    lengths.Add(length);
                }
            }

            return lengths;
        }

        // The floor as it stands: each main-path room with the doors no loop has claimed, and the rooms of loops so far.
        private FloorSoFar FloorNow(int loopsLeft)
        {
            List<int> doors = this.SpineRooms
                .Select(room => room.Template.Ports.Count(port => !this._anchorReservedPorts.Contains(PortKey(room.Id, port.Name))))
                .ToList();
            int neighbors = this.Pins.Values.Sum(pin => pin.RequiredNeighborTemplates.Count);
            return new FloorSoFar(doors.Count, doors, this._g.NodeCount - doors.Count - neighbors, loopsLeft);
        }

        // Whether a loop of this many rooms between x and y still leaves the guaranteed loops after it a place.
        private bool LeavesPlacesFor(GraphNode x, GraphNode y, int loopsAfter, int rooms)
        {
            if (loopsAfter <= 0)
            {
                return true;
            }

            FloorSoFar now = this.FloorNow(loopsAfter);
            List<int> doors = now.PathDoors.ToList();
            doors[this.SpineIndexOf(x)]--;
            doors[this.SpineIndexOf(y)]--;
            return this._needs.Missing(now with { PathDoors = doors, SideRooms = now.SideRooms + rooms }) == null;
        }

        // The lower median of the alphabet's through distances: a typical room's centre-to-centre run. 0 when no
        // template is spatial, which leaves the length order ascending.
        private static int RouteStrideCells(IReadOnlyList<INodeTemplate> alphabet)
        {
            var distances = new List<int>(alphabet.Count);
            foreach (INodeTemplate template in alphabet)
            {
                if (template is ISpatialNodeTemplate spatial)
                {
                    distances.Add(TemplateGeometry.ThroughDistanceCells(spatial.FootprintCells, template.Ports.OfType<ISpatialPort>().ToList()));
                }
            }

            if (distances.Count == 0)
            {
                return 0;
            }

            distances.Sort();
            return distances[(distances.Count - 1) / 2];
        }

        // Fisher-Yates over a stream derived from the floor seed, so equal seeds visit sequences in equal order.
        private void ShuffleSeeded(List<INodeTemplate> templates, string passKey, StringName anchorId)
        {
            IRng rng = this._rngFactory(SeedManager.DeriveChild(this._floorSeed, passKey, "compose", anchorId.ToString()));
            for (int i = templates.Count - 1; i > 0; i--)
            {
                int j = (int)rng.GetRndLong(i + 1);
                (templates[i], templates[j]) = (templates[j], templates[i]);
            }
        }

        // Lays the pair's route by TRIAL: each candidate template sequence is committed to the partial graph
        // and offered to the layout; the first that closes on the frozen layout stays. A sequence CommitRoute
        // rejects (port types do not chain) spends no budget; a sequence the layout refuses spends one unit
        // and is rolled back, including the node ordinals it consumed. The budget is
        // min(sequence count, RouteCompositionCeiling); rejected sequences are bounded separately at
        // RouteCompositionCeiling * RouteScanPerTrial, after which the pair ends. Consumes one route ordinal, like LayRouteBetween.
        private bool ComposeRoute(
            AnchorPair pair, List<INodeTemplate> openers, List<INodeTemplate> closers, AlternateRouteSpec spec,
            string passKey, int loopsAfter, out int trialsSpent, out long sequencesRejected)
        {
            trialsSpent = 0;
            sequencesRejected = 0;
            int routeOrdinal = this._routeOrdinal++;

            List<INodeTemplate> alphabet = this.RouteAlphabet();
            List<int> fitting = this.FittingRouteLengths(spec, loopsAfter);
            if (alphabet.Count == 0 || fitting.Count == 0)
            {
                return false;
            }

            IReadOnlyList<int> lengths = RouteLengthsByGap(
                fitting,
                this._layout.CorridorCells(pair.X.Id, pair.XPort.Name, pair.Y.Id, pair.YPort.Name),
                RouteStrideCells(alphabet));

            this.ShuffleSeeded(alphabet, passKey, pair.X.Id);
            List<INodeTemplate> orderedOpeners = alphabet.Where(openers.Contains).ToList();
            List<INodeTemplate> orderedClosers = alphabet.Where(closers.Contains).ToList();

            long sequenceCount = 0;
            foreach (int length in lengths)
            {
                long forLength = SequenceCount(RouteSlots(orderedOpeners, alphabet, orderedClosers, length));
                sequenceCount = sequenceCount > long.MaxValue - forLength ? long.MaxValue : sequenceCount + forLength;
            }

            long budget = Math.Min(sequenceCount, RouteCompositionCeiling);
            long scanCap = (long)RouteCompositionCeiling * RouteScanPerTrial;
            foreach (IReadOnlyList<INodeTemplate> sequence in RouteSequences(orderedOpeners, alphabet, orderedClosers, lengths))
            {
                if (trialsSpent >= budget || sequencesRejected >= scanCap)
                {
                    return false;
                }

                int ordinalBase = this._draw.Ordinal;
                var prov = new List<(StringName Id, INodeTemplate Template)>(sequence.Count);
                foreach (INodeTemplate template in sequence)
                {
                    prov.Add((new StringName($"{passKey}{Sep}{this._draw.Ordinal++}"), template));
                }

                PartialGraph.GraphCheckpoint cp = this._g.Checkpoint();
                if (!this.CommitRoute(pair, prov, routeOrdinal, spec.EffectiveConstraints))
                {
                    this._g.RollbackTo(cp);
                    this._draw.Ordinal = ordinalBase;
                    sequencesRejected++;
                    continue;
                }

                if (this._layout.Lay(this._g.ToFloorGraph()) == null)
                {
                    return true;
                }

                this._g.RollbackTo(cp);
                this._draw.Ordinal = ordinalBase;
                trialsSpent++;
            }

            return false;
        }

        private readonly struct AnchorPair
        {
            public AnchorPair(GraphNode x, IGraphPort xPort, GraphNode y, IGraphPort yPort)
            {
                this.X = x;
                this.XPort = xPort;
                this.Y = y;
                this.YPort = yPort;
            }

            public GraphNode X { get; }
            public IGraphPort XPort { get; }
            public GraphNode Y { get; }
            public IGraphPort YPort { get; }
        }

        /// <summary>
        ///     Selects up to <paramref name="count" /> divergence/rejoin anchor pairs from
        ///     <see cref="EnumerateEligiblePairs" />; selection is EndpointWeight-biased via a seeded weighted
        ///     pick, and each pick consumes a spare port on X and Y so later pairs see the reduced pool.
        ///     A <paramref name="required" /> pick also leaves the picks after it a place.
        ///     <paramref name="passKey" /> discriminates the RNG sub-stream per calling pass, so the
        ///     guaranteed and opportunistic passes never share a draw stream.
        /// </summary>
        private List<AnchorPair> PickAnchorPairs(
            string passKey, int count, int minSep, int maxSep, IReadOnlyList<EndpointWeight> weights, bool required = false)
        {
            var result = new List<AnchorPair>();
            if (!this._g.TryGetMetrics(out _))
            {
                return result; // no spine ⇒ no anchors (defensive; spine is laid first)
            }

            for (int pick = 0; pick < count; pick++)
            {
                List<(GraphNode X, GraphNode Y)> eligible = this.EnumerateEligiblePairs(minSep, maxSep);
                if (required)
                {
                    int rooms = (pick + 1) * this._needs.ShortestLoop;
                    eligible = eligible.Where(p => this.LeavesPlacesFor(p.X, p.Y, count - pick - 1, rooms)).ToList();
                }

                if (eligible.Count == 0)
                {
                    break;
                }

                var choices = new List<((GraphNode X, GraphNode Y) Pair, long Weight)>(eligible.Count);
                foreach ((GraphNode X, GraphNode Y) p in eligible)
                {
                    choices.Add((p, this.EndpointWeightProduct(p, weights)));
                }

                var rng = this._rngFactory(SeedManager.DeriveChild(this._floorSeed, passKey, "anchors", pick.ToString()));
                long total = WeightedPick.TotalWeight(choices);
                (GraphNode X, GraphNode Y) chosen = WeightedPick.Pick(choices, rng.GetRndLong(total));

                (IGraphPort xPort, IGraphPort yPort) = this.FittingDoorPairs(chosen.X, chosen.Y).First();

                this._anchorReservedPorts.Add(PortKey(chosen.X.Id, xPort.Name));
                this._anchorReservedPorts.Add(PortKey(chosen.Y.Id, yPort.Name));
                result.Add(new AnchorPair(chosen.X, xPort, chosen.Y, yPort));
            }

            return result;
        }

        // Metrics are guaranteed live here (PickAnchorPairs early-returns without them), so
        // RequiresMetrics endpoint rules are always active — no gating, unlike the pre-Sink
        // placement path in PlacementWeightProduct.
        private long EndpointWeightProduct((GraphNode X, GraphNode Y) pair, IReadOnlyList<EndpointWeight> weights)
        {
            long w = 1;
            foreach (EndpointWeight ew in weights)
            {
                w *= ew.Weight(pair.X, EndpointRole.Divergence, this._g);
                w *= ew.Weight(pair.Y, EndpointRole.Rejoin, this._g);
            }

            // Generator-side clamp: WeightedPick rejects a zero total, and a neutral weight is 1.
            return Math.Max(1L, w);
        }

        // Every pair of rooms that may end a loop, ordered by place on the main path: both between the entrance and the
        // exit, on one side of every gate, a door free on each that fits the other, and their distance, counted along the
        // main path, in range.
        private List<(GraphNode X, GraphNode Y)> EnumerateEligiblePairs(int minSep, int maxSep)
        {
            var pairs = new List<(GraphNode X, GraphNode Y)>();
            for (int i = 1; i < this.SpineRooms.Count - 1; i++)
            {
                for (int j = i + 1; j < this.SpineRooms.Count - 1; j++)
                {
                    GraphNode x = this.SpineRooms[i];
                    GraphNode y = this.SpineRooms[j];
                    if (IsAnchorPairEligible(i, j, minSep, maxSep)
                        && this.GatesBefore(x) == this.GatesBefore(y)
                        && this.FittingDoorPairs(x, y).Any())
                    {
                        pairs.Add((x, y));
                    }
                }
            }

            return pairs;
        }

        private int SpineIndexOf(GraphNode room)
        {
            int index = 0;
            while (this.SpineRooms[index] != room)
            {
                index++;
            }

            return index;
        }

        // The gated spine edges between the Source and this spine room. A loop whose ends differ here walks around a gate.
        private int GatesBefore(GraphNode spineRoom)
        {
            int index = this.SpineIndexOf(spineRoom);
            return this.Pins.Count(pin => pin.Key < index && pin.Value.GateExitEdge);
        }

        private IEnumerable<(IGraphPort X, IGraphPort Y)> FittingDoorPairs(GraphNode x, GraphNode y)
            => GraphGenerator.FittingDoorPairs(
                x.Template.Ports,
                y.Template.Ports,
                port => this.IsAnchorDoorOpen(x, port),
                port => this.IsAnchorDoorOpen(y, port));

        // Open, and not already reserved as a loop end, so two loops cannot claim one door.
        private bool IsAnchorDoorOpen(GraphNode node, IGraphPort port)
            => this._draw.IsDoorOpen(node.Id, port.Name) && !this._anchorReservedPorts.Contains(PortKey(node.Id, port.Name));

        /// <summary>
        ///     Lays a route of routing nodes from <c>pair.X</c> and closes onto <c>pair.Y</c>. Template
        ///     selection is deterministic per slot, so a route either resolves every slot or fails
        ///     outright (no admissible template — returns false; guaranteed routes re-roll the floor,
        ///     opportunistic routes soft-skip). Commits AddNode + Connect only once the full chain
        ///     resolves; closure onto Y is topological (Y's reserved spare port).
        /// </summary>
        private bool LayRouteBetween(AnchorPair pair, AlternateRouteSpec spec, string passKey, int? requiredAfter = null)
        {
            // Captured once per call (before any early return) so a dangling partial commit still consumes
            // its unique ordinal — harmless, and keeps every committed route's ordinal route-unique.
            int routeOrdinal = this._routeOrdinal++;

            int routeLen;
            int shortest = spec.Length?.Min ?? 1;
            int longest = spec.Length?.Max ?? 1;
            if (requiredAfter is { } after)
            {
                // A guaranteed loop takes only a length that leaves the ones after it their rooms.
                List<int> kept = this.FittingRouteLengths(spec, loopsAfter: 0, roomsAfter: after * this._needs.ShortestLoop);
                if (kept.Count == 0)
                {
                    return false;
                }

                routeLen = this.DrawAmong(kept, passKey, "len" + pair.X.Id);
                (shortest, longest) = (kept[0], kept[^1]);
            }
            else
            {
                routeLen = Math.Max(1, this.DrawCount(spec.Length, fallback: 1, passKey, "len" + pair.X.Id));
            }

            // Closure-parity: the loop cycle (route-side + spine-side edges) must be EVEN to close on the
            // grid. Nudge the drawn length to the parity that the anchor spine-distance demands — an odd
            // cycle is provably un-embeddable, so this is the difference between a closable loop and a
            // guaranteed re-roll. Spine-distance is exact for the first loop (spine-only metrics); later
            // loops approximate via the live source-distance, which is acceptable for a parity nudge.
            if (spec.Length != null && this._g.TryGetMetrics(out IGraphMetrics metrics))
            {
                int anchorDistance = metrics.DistanceFromSource(pair.Y) - metrics.DistanceFromSource(pair.X);
                routeLen = AdjustRouteLengthForClosure(routeLen, anchorDistance, shortest, longest);
            }

            routeLen = Math.Min(routeLen, this.BudgetMax - this._g.NodeCount); // the live ceiling closes a route early
            if (routeLen < 1)
            {
                return false; // budget left no room for even one routing node
            }

            // Each room is drawn against the rules beside the rooms already laid: a route refused after the draw has no
            // second pick.
            PartialGraph.GraphCheckpoint cp = this._g.Checkpoint();
            GraphNode prevNode = pair.X;
            IGraphPort prevPort = pair.XPort;
            for (int i = 0; i < routeLen; i++)
            {
                int ord = this._draw.Ordinal++;
                var id = new StringName($"{passKey}{Sep}{ord}");
                bool closing = i == routeLen - 1;

                // minPorts 2: a route node must pass through (entry + exit).
                (INodeTemplate? template, PortSlot? _) = this._draw.SelectTemplate(
                    id, Array.Empty<PortSlot>(), prevPort, Array.Empty<SlotWeight>(), Array.Empty<SlotConstraint>(),
                    passKey, ord, EdgeProvenanceKind.Loop, forced: null, pref: TemplateRole.Connector, minPorts: 2,
                    admits: t => this.RouteRoomPorts(t, prevNode, prevPort, pair, closing, spec.EffectiveConstraints) != null);
                if (template == null)
                {
                    this._g.RollbackTo(cp);
                    return false; // no admissible routing template — deterministic, retry cannot help
                }

                var ports = this.RouteRoomPorts(template, prevNode, prevPort, pair, closing, spec.EffectiveConstraints)!.Value;
                (prevNode, prevPort) = this.AppendRouteRoom(id, template, ports, prevNode, prevPort, routeOrdinal);
            }

            this.CloseRoute(pair, prevNode, prevPort, routeOrdinal);

            // Keep the route only if the layout has a place for it, so it never ships as an unembeddable loop — which
            // would otherwise force a whole-floor re-roll at the embed stage.
            if (this._layout.Lay(this._g.ToFloorGraph()) != null)
            {
                this._g.RollbackTo(cp);
                return false;
            }

            return true;
        }

        // Lays a composed sequence X → n1 → … → Y node by node, so each constraint sees the route laid so far. A false
        // return can leave part of the route in the graph, so the caller checkpoints first and rolls back.
        private bool CommitRoute(
            AnchorPair pair, List<(StringName Id, INodeTemplate Template)> prov, int routeOrdinal,
            IReadOnlyList<SlotConstraint> constraints)
        {
            GraphNode prevNode = pair.X;
            IGraphPort prevPort = pair.XPort;
            for (int i = 0; i < prov.Count; i++)
            {
                INodeTemplate template = prov[i].Template;
                var ports = this.RouteRoomPorts(template, prevNode, prevPort, pair, i == prov.Count - 1, constraints);
                if (ports == null)
                {
                    return false;
                }

                (prevNode, prevPort) = this.AppendRouteRoom(prov[i].Id, template, ports.Value, prevNode, prevPort, routeOrdinal);
            }

            this.CloseRoute(pair, prevNode, prevPort, routeOrdinal);
            return true;
        }

        // The doors a route room would use when entered from prevPort, or null when they do not chain or a placement
        // rule refuses the room there. The entry is the first fitting door that leaves a way on; the closing room's way on
        // must fit Y's door, and that room also neighbours Y, so it is judged from that side too.
        private (IGraphPort Entry, IGraphPort Exit)? RouteRoomPorts(
            INodeTemplate template, GraphNode prevNode, IGraphPort prevPort, AnchorPair pair, bool closing,
            IReadOnlyList<SlotConstraint> constraints)
        {
            foreach (IGraphPort entry in template.Ports)
            {
                if (!PortCompatibility.Matches(prevPort, entry))
                {
                    continue;
                }

                IGraphPort? exit = template.Ports.FirstOrDefault(
                    p => p.Name != entry.Name && (!closing || PortCompatibility.Matches(p, pair.YPort)));
                if (exit == null)
                {
                    continue;
                }

                bool admitted = this._draw.PassesConstraints(
                        new Placement(new PortSlot(prevNode, prevPort), entry, template, EdgeProvenanceKind.Loop), constraints)
                    && (!closing || this._draw.PassesConstraints(
                        new Placement(new PortSlot(pair.Y, pair.YPort), exit, template, EdgeProvenanceKind.Loop), constraints));
                return admitted ? (entry, exit) : null;
            }

            return null;
        }

        private (GraphNode Node, IGraphPort Exit) AppendRouteRoom(
            StringName id, INodeTemplate template, (IGraphPort Entry, IGraphPort Exit) ports,
            GraphNode prevNode, IGraphPort prevPort, int routeOrdinal)
        {
            GraphNode node = this._g.AddNode(id, template);
            this._g.Connect(prevNode, prevPort, node, ports.Entry, provenance: new EdgeProvenance(EdgeProvenanceKind.Loop, routeOrdinal));
            return (node, ports.Exit);
        }

        // Closure onto Y is topological (Y's reserved spare port).
        private void CloseRoute(AnchorPair pair, GraphNode last, IGraphPort lastExit, int routeOrdinal)
            => this._g.Connect(last, lastExit, pair.Y, pair.YPort, provenance: new EdgeProvenance(EdgeProvenanceKind.Loop, routeOrdinal));

        // ── Opportunistic routes (best-effort decoration) ───────────────────

        private void LayOpportunisticRoutes()
        {
            AlternateRouteSpec? spec = this._config.AlternateRoutes;
            if (spec == null)
            {
                return;
            }

            int opportunistic = this.DrawCount(spec.OpportunisticCount, fallback: 0, "opportunistic", "count");
            if (opportunistic <= 0)
            {
                return;
            }

            List<AnchorPair> pairs = this.PickAnchorPairs("opportunistic", opportunistic, spec.MinAnchorSeparation, spec.MaxAnchorSeparation, spec.EffectiveAttachmentWeights);
            int laid = 0;
            foreach (AnchorPair pair in pairs)
            {
                if (this._g.NodeCount >= this.BudgetMax)
                {
                    break;
                }

                if (this.LayRouteBetween(pair, spec, "opportunistic"))
                {
                    laid++;
                }

                // else: soft-skip — an opportunistic route that cannot close is simply dropped.
            }

            int requestedMin = spec.OpportunisticCount?.Min ?? 0;
            if (laid < requestedMin)
            {
                this.Warn(new Violation(
                    ViolationKind.AlternateRoutesUnfilled, Severity.Warning,
                    $"Laid {laid} opportunistic routes; {requestedMin} requested."));
            }
        }

        // ── Branches (dead-end offshoots) ───────────────────────────────────

        private void LayBranches()
        {
            BranchSpec? spec = this._config.Branching;
            if (spec == null)
            {
                return;
            }

            int count = this.DrawCount(spec.Count, fallback: 0, "branch", "count");
            if (count <= 0)
            {
                return;
            }

            // A branch with fanout 0 grows no children — a degenerate "branch" that silently breaks
            // Count.Min's promise of at least one branch. FanOut.Min defaults to 0 (an unset IntRange),
            // so this single per-floor draw can roll 0 and zero EVERY branch on the floor. Floor the
            // branching factor at 1 whenever branching is requested (guard at the consumption site, per
            // the inspector-driven-range rule), so no profile can void Count.Min via an orthogonal knob.
            int fanout = Math.Max(1, this.DrawCount(spec.FanOut, fallback: 1, "branch", "fanout"));
            var weights = spec.EffectiveWeights;
            var constraints = spec.EffectiveConstraints;

            // With positions: branches get the same anchor RETRY the geometry-aware loops have — a graph-order
            // anchor the loops boxed in is excluded and the next distinct anchor is tried, instead of the
            // stateless picker re-selecting the same doomed node every iteration.
            if (this._layout is not OpenLayout)
            {
                this.LayBranchesValidated(spec, count, fanout, weights, constraints);
                return;
            }

            int grown = 0;
            for (int b = 0; b < count; b++)
            {
                // The joint (slot, template) draw now selects the branch anchor from every open
                // (node, port) pair, so the anchor node is seed-varying instead of always spine⟨0⟩.
                IReadOnlyList<PortSlot> anchors = this.PickBranchAnchors();
                if (anchors.Count == 0)
                {
                    break; // no node has a spare port — stop branching
                }

                int before = this._g.NodeCount;
                this.GrowBranch(anchors, this.DrawDepth(spec, b), fanout, weights, constraints, b);
                if (this._g.NodeCount > before)
                {
                    grown++;
                }
            }

            int branchMin = spec.Count?.Min ?? 0;
            if (grown < branchMin)
            {
                this.Warn(new Violation(
                    ViolationKind.BranchesUnfilled, Severity.Warning,
                    $"Grew {grown} branches; BranchSpec.Count.Min is {branchMin}."));
            }
        }

        // Branch placement with positions: try candidate anchors until one grows >=1 child, EXCLUDING any
        // anchor whose growth was rolled back (its spare port opens into loop-occupied grid). The
        // authoritative free-space gate is GrowBranch's per-child Lay; this supplies only
        // the retry-across-distinct-anchors the stateless PickBranchAnchor lacked. Candidate order is
        // graph-insertion (deterministic); a good anchor with spare ports left can host later branches too.
        private void LayBranchesValidated(
            BranchSpec spec, int count, int fanout,
            IReadOnlyList<SlotWeight> weights, IReadOnlyList<SlotConstraint> constraints)
        {
            var candidates = this._g.Nodes
                .Where(n => this._draw.OpenDoor(n) != null)
                .ToList();
            var doomed = new HashSet<StringName>();

            int grown = 0;
            for (int b = 0; b < count; b++)
            {
                int depth = this.DrawDepth(spec, b);
                if (depth <= 0)
                {
                    continue; // an empty branch says nothing about the anchors, so none may be written off for it
                }

                bool placed = false;
                foreach (GraphNode anchor in candidates)
                {
                    if (doomed.Contains(anchor.Id) || this._draw.OpenDoor(anchor) == null)
                    {
                        continue;
                    }

                    int before = this._g.NodeCount;
                    this.GrowBranch(this._draw.OpenDoors(anchor), depth, fanout, weights, constraints, b);
                    if (this._g.NodeCount > before)
                    {
                        grown++;
                        placed = true;
                        break;
                    }

                    doomed.Add(anchor.Id); // grew nothing on the frozen grid — never useful again this floor
                }

                if (!placed)
                {
                    break; // no remaining candidate anchor can host a branch on this floor
                }
            }

            int branchMin = spec.Count?.Min ?? 0;
            if (grown < branchMin)
            {
                this.Warn(new Violation(
                    ViolationKind.BranchesUnfilled, Severity.Warning,
                    $"Grew {grown} branches; BranchSpec.Count.Min is {branchMin}."));
            }
        }

        private int DrawDepth(BranchSpec spec, int branch)
            => this.DrawCount(spec.Depth, fallback: 1, "branch", $"depth{Sep}{branch}");

        // rootOrdinal = the b-th branch growth (the LayBranches loop index); the whole tree under this
        // root shares it, even when a branch roots on a node an earlier branch created. anchors = the open
        // (node, port) slots the first child may leave from; the other children leave the same node, and
        // a node with no open slot ends the branch.
        private void GrowBranch(
            IReadOnlyList<PortSlot> anchors, int depth, int fanout,
            IReadOnlyList<SlotWeight> weights, IReadOnlyList<SlotConstraint> constraints, int rootOrdinal)
        {
            if (depth <= 0)
            {
                return;
            }

            GraphNode? parent = null;
            for (int f = 0; f < fanout; f++)
            {
                if (this._g.NodeCount >= this.BudgetMax)
                {
                    return; // live ceiling
                }

                // Re-read per child: a sibling has consumed one of the parent's ports.
                IReadOnlyList<PortSlot> openSlots = parent == null ? anchors : this._draw.OpenDoors(parent);
                if (openSlots.Count == 0)
                {
                    return; // no spare port to grow from — stop this branch
                }

                PartialGraph.GraphCheckpoint cp = this._g.Checkpoint();

                // Free-growth passes (spine + branch) prefer Body — branches dead-end into pocket
                // rooms; only routing passes prefer Connector (design-se §2). The joint draw selects
                // the (anchor slot, template) pair, so the branch's attachment node+port is seed-varying.
                var rules = new RoomRules("branch", constraints, weights, MinDoors: 1);
                if (this._draw.Join(openSlots, rules, new EdgeProvenance(EdgeProvenanceKind.Branch, rootOrdinal)) is not
                    { Room: var child, From: { } slot })
                {
                    return; // no admissible (slot, template) — soft-skip the rest of this branch
                }

                parent = (GraphNode)slot.Node;

                // A child the layout has no place for is rolled back and the next fanout slot is tried, rather than
                // shipping an unembeddable branch.
                if (this._layout.Lay(this._g.ToFloorGraph()) != null)
                {
                    this._g.RollbackTo(cp);
                    continue;
                }

                this.GrowBranch(this._draw.OpenDoors(child), depth - 1, fanout, weights, constraints, rootOrdinal);
            }
        }

        private List<PortSlot> PickBranchAnchors()
        {
            var anchors = new List<PortSlot>();
            foreach (GraphNode node in this._g.Nodes)
            {
                anchors.AddRange(this._draw.OpenDoors(node));
            }

            return anchors;
        }

        // Records a non-fatal advisory and mirrors it to the log, so silent soft-degradations
        // (under-filled branches / routes / budget) surface in the post-run godot.log for debugging —
        // not only in the returned result's warning list. Warning level never fails a test (only Error
        // does), so this is safe on every generator path (all of which run under the Godot runtime).
        private void Warn(Violation v)
        {
            this._warnings.Add(v);
            JmoLogger.Warning(this, $"[ProcGen] {v.Reason}: {v.Detail}");
        }

        // ── Counts + seeds ──────────────────────────────────────────────────

        private int DrawCount(IntRange? spec, int fallback, string passKey, string tag)
        {
            if (spec == null)
            {
                return fallback;
            }

            int span = spec.Max - spec.Min; // >= 0 by IntRange.Validate
            if (span <= 0)
            {
                return spec.Min;
            }

            var rng = this._rngFactory(SeedManager.DeriveChild(this._floorSeed, passKey, tag));
            return RangeRoll.Within(spec, rng.GetRndLong(span + 1));
        }

        // One of the values a required pass kept, on the same seed stream and roll as a draw over the whole range.
        private int DrawAmong(IReadOnlyList<int> values, string passKey, string tag)
        {
            if (values.Count == 1)
            {
                return values[0];
            }

            var rng = this._rngFactory(SeedManager.DeriveChild(this._floorSeed, passKey, tag));
            return values[(int)rng.GetRndLong(values.Count)];
        }

        // ── Result materialization ──────────────────────────────────────────

        public GraphGenerationResult ToResult(bool succeeded)
        {
            IFloorGraph? graph = this._g.HasSpineEndpoints ? this._g.ToFloorGraph() : null;
            return new GraphGenerationResult(graph, this._warnings.ToList(), succeeded);
        }

        public static GraphGenerationResult Failure(Violation cause)
            => new(
                null,
                new List<Violation> { cause },
                succeeded: false);

        private static string PortKey(StringName nodeId, StringName portName)
            => $"{nodeId}{Sep}{portName}";
    }
}
