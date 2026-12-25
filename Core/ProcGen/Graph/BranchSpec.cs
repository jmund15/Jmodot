namespace Jmodot.Core.ProcGen.Graph;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.Shared;

/// <summary>
///     The isolated spec for branches (dead-end offshoots): how many (<see cref="Count" />), how
///     deep each reaches (<see cref="Depth" />), and the branching factor (<see cref="FanOut" />),
///     plus structure-local placement rules. Draws from the global config; never cross-references
///     the spine or alternate-route specs (two-tier isolation). Depth bounds topology only —
///     recursive branch expansion is a generation-time (P3a.6) concern.
/// </summary>
[GlobalClass, Tool]
public sealed partial class BranchSpec : Resource, IResourceConfigurationWarnings
{
    /// <summary>Inclusive count of branches to grow off the graph. Null leaves it to the generator default.</summary>
    [ExportGroup("Topology")]
    [Export] public IntRange? Count { get; private set; }

    /// <summary>Inclusive per-branch depth (node reach from its attachment point). Null leaves it to the generator default.</summary>
    [Export] public IntRange? Depth { get; private set; }

    /// <summary>Inclusive count of rooms that leave each room of a side path, and of side-path rooms that leave the room it starts from. Drawn for each, never below 1; a Depth of 1 has only the second. Null means 1.</summary>
    [Export] public IntRange? FanOut { get; private set; }

    /// <summary>Structure-local HARD filters for branch placements (combined with global constraints). Empty slots dropped by <see cref="EffectiveConstraints" />.</summary>
    [ExportGroup("Placement Rules")]
    [Export] public Godot.Collections.Array<SlotConstraint?> Constraints { get; private set; } = new();

    /// <summary>Structure-local SOFT biases for branch placements (combined with global weights). Empty slots dropped by <see cref="EffectiveWeights" />.</summary>
    [Export] public Godot.Collections.Array<SlotWeight?> Weights { get; private set; } = new();

    /// <summary>Null-filtered view of <see cref="Constraints" />, recomputed per read.</summary>
    public IReadOnlyList<SlotConstraint> EffectiveConstraints =>
        this.Constraints.Where(c => c != null).Cast<SlotConstraint>().ToList();

    /// <summary>Null-filtered view of <see cref="Weights" />, recomputed per read.</summary>
    public IReadOnlyList<SlotWeight> EffectiveWeights =>
        this.Weights.Where(w => w != null).Cast<SlotWeight>().ToList();

    /// <inheritdoc />
    public string[] GetResourceConfigurationWarnings()
        => new[]
            {
                this.Count?.CountFault(nameof(this.Count)),
                this.Depth?.CountFault(nameof(this.Depth)),
                this.FanOut?.CountFault("Fan Out"),
            }
            .OfType<string>()
            .ToArray();

    #region Test Helpers
#if TOOLS
    internal void SetCount(IntRange? value) => this.Count = value;
    internal void SetDepth(IntRange? value) => this.Depth = value;
    internal void SetFanOut(IntRange? value) => this.FanOut = value;
    internal void SetConstraints(Godot.Collections.Array<SlotConstraint?> value) => this.Constraints = value;
    internal void SetWeights(Godot.Collections.Array<SlotWeight?> value) => this.Weights = value;
#endif
    #endregion
}
