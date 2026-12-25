namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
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
    ///     One floor-build attempt's mutable working set: the builder and the accumulated soft warnings. Re-created per attempt so a re-roll
    ///     starts from a clean graph.
    /// </summary>
    private sealed class GenState
    {
        private readonly ISkeletonConfig _config;
        private readonly FloorDice _dice;

        // Where the rooms sit: every part is laid as it is drawn, so only parts with a place stay.
        private readonly ILayoutSession _layout;

        private readonly PartialGraph _g;
        private readonly List<Violation> _warnings = new();

        // The one way a room joins the floor, and the node ordinal every pass shares.
        private readonly RoomDraw _draw;

        // Loop routes may only anchor on the main path's rooms (BlockExtractor's tree-path invariant: the non-Loop
        // skeleton must connect every pair of route anchors).
        private readonly SpinePass _mainPath;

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
            this._dice = new FloorDice(floorSeed, rngFactory);
            this._layout = layout;
            this._g = new PartialGraph(layout);
            this._draw = new RoomDraw(config, this._g, this._dice);
            this._mainPath = new SpinePass(config, needs, this._draw, this._g, this.BudgetMax);
        }

        private int BudgetMax => this._config.NodeBudget?.Max ?? int.MaxValue;

        public bool BuildFloor(out Violation cause)
        {
            int length = Math.Max(1, this._dice.Among(this._lengths, "spine", "length"));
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

            if (!this.LayLoops(out cause))
            {
                return false;
            }

            this.LayBranches();

            int budgetMin = this._config.NodeBudget?.Min ?? 0;
            if (this._g.NodeCount < budgetMin)
            {
                this.Warn(new Violation(
                    ViolationKind.BudgetUnfilled, Severity.Warning,
                    $"The floor has {this._g.NodeCount} rooms, under the Room Budget minimum ({budgetMin})."));
            }

            return true;
        }

        // ── Loops ───────────────────────────────────────────────────────────

        private bool LayLoops(out Violation cause)
        {
            cause = default;
            if (this._config.AlternateRoutes is not { } spec)
            {
                return true;
            }

            var loops = new LoopPass(
                this._config, this._needs, this._mainPath, this._draw, this._g, this._layout, this._dice, this.BudgetMax);
            if (!loops.LayGuaranteed(spec, out cause))
            {
                return false; // a guaranteed loop could not be laid: re-roll
            }

            int laid = loops.LayExtra(spec);
            int requestedMin = spec.OpportunisticCount?.Min ?? 0;
            if (laid < requestedMin)
            {
                this.Warn(new Violation(
                    ViolationKind.AlternateRoutesUnfilled, Severity.Warning,
                    $"Laid {laid} extra loops; at least {requestedMin} asked for."));
            }

            return true;
        }

        // ── Branches (dead-end offshoots) ───────────────────────────────────

        private void LayBranches()
        {
            BranchSpec? spec = this._config.Branching;
            if (spec == null)
            {
                return;
            }

            int grown = new BranchPass(this._draw, this._g, this._layout, this._dice, this.BudgetMax).Lay(spec);
            int branchMin = spec.Count?.Min ?? 0;
            if (grown < branchMin)
            {
                this.Warn(new Violation(
                    ViolationKind.BranchesUnfilled, Severity.Warning,
                    $"Grew {grown} side paths; Branching 'Count' asks for at least {branchMin}."));
            }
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
    }
}
