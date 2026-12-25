namespace Jmodot.Core.ProcGen.Graph;

using System.Collections.Generic;
using Jmodot.Core.Shared;

/// <summary>
///     The single global engine seam the floor-graph generator (P3a.6) reads: the shared procgen
///     context — template pool, global placement rules, node budget, pinned placements, and the
///     three isolated per-structure specs (<see cref="SpineSpec" />, <see cref="AlternateRouteSpec" />,
///     <see cref="BranchSpec" />). The load-bearing invariant: specs never cross-reference each
///     other — their only shared channel is this global config (the "draws-from-global" contract);
///     effective rules per placement = global ∪ structure-local.
///     <para>
///         Consumed polymorphically — the generator never downcasts to the concrete profile (BOUNDARY
///         invariant). <c>FloorSetup</c> is the one check of a config; a game's own extra check goes on
///         its config or room class as an <c>IResourceConfigurationWarnings</c> and only adds faults: the library's
///         checks run on every room whatever it reports, so it does not forward them. A config that is a Resource also
///         returns <c>FloorSetup.CrossFaultsOf(this)</c> from its check, so the Inspector shows them.
///     </para>
/// </summary>
public interface ISkeletonConfig
{
    /// <summary>The pool of node templates the generator may place, null-filtered and viewed through the engine contract.</summary>
    IReadOnlyList<INodeTemplate> TemplatePool { get; }

    /// <summary>Global HARD placement filters applied to every candidate (null-filtered). Combined with each structure's locals: effective = global ∪ local.</summary>
    IReadOnlyList<SlotConstraint> GlobalConstraints { get; }

    /// <summary>Global SOFT placement biases applied to every survivor (null-filtered). Combined with each structure's locals.</summary>
    IReadOnlyList<SlotWeight> GlobalWeights { get; }

    /// <summary>Inclusive total node-count budget for the whole floor graph. Null leaves it to the generator default.</summary>
    IntRange? NodeBudget { get; }

    /// <summary>Forced placements the generator must honor (null-filtered).</summary>
    IReadOnlyList<PinnedPlacement> Pins { get; }

    /// <summary>The main-path spec, or null to leave spine shape to the generator default.</summary>
    SpineSpec? Spine { get; }

    /// <summary>The alternate-route spec, or null for none.</summary>
    AlternateRouteSpec? AlternateRoutes { get; }

    /// <summary>The branch spec, or null for none.</summary>
    BranchSpec? Branching { get; }
}
