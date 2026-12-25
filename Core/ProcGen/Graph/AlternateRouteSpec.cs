namespace Jmodot.Core.ProcGen.Graph;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.Shared;

/// <summary>
///     The isolated spec for alternate routes (parallel paths off the spine): how many GUARANTEED
///     loops co-planned with the spine backbone (<see cref="GuaranteedCount" />), how many extra
///     OPPORTUNISTIC loops decorated afterward (<see cref="OpportunisticCount" />), how long each
///     (<see cref="Length" />), the minimum spine separation between a loop's divergence and rejoin
///     endpoints (<see cref="MinAnchorSeparation" />), where they attach
///     (<see cref="AttachmentWeights" />), plus structure-local placement rules. Draws from the
///     global config; never cross-references the spine or branch specs (two-tier isolation).
/// </summary>
[GlobalClass, Tool]
public sealed partial class AlternateRouteSpec : Resource, IResourceConfigurationWarnings
{
    /// <summary>Whether loop edges may use synthesized connector corridors.</summary>
    [Export]
    public ConnectorPolicy ConnectorPolicy { get; private set; } = ConnectorPolicy.Closable;

    /// <summary>Longest corridor, in cells, a loop may synthesize to close: the gap plus any sideways shift between facing doors, junction to junction for any other shape; ignored under AbutmentOnly. 0 = bounded only by the envelope's longest side. Guaranteed routes are composed to close within the cap on the progressive-embed path (FloorPipelineSettings.UseProgressiveEmbed); on other paths the cap only rejects longer closures. Ports with slack along their walls close a loop flush or across a few cells, so they hold a shorter cap than a pool of fixed ports; too short a cap for the port pool fails to close loops.</summary>
    [Export(PropertyHint.Range, "0,64,or_greater")] public int MaxConnectorLengthCells { get; private set; }

    /// <summary>The loop-closure rules this spec hands the embedder: <see cref="ConnectorPolicy" /> and <see cref="MaxConnectorLengthCells" />.</summary>
    public ConnectorRules ConnectorRules => new(this.ConnectorPolicy, this.MaxConnectorLengthCells);

    /// <summary>Inclusive count of GUARANTEED loops — co-planned with the spine, closure guaranteed (anchors reserved during spine layout). Null leaves it to the generator default. The Inspector tells you when no main path can hold this many.</summary>
    [ExportGroup("Topology")]
    [Export] public IntRange? GuaranteedCount { get; private set; }

    /// <summary>Inclusive count of OPPORTUNISTIC loops — extra best-effort routes decorated after the backbone; soft-skipped if they cannot close. Null leaves it to the generator default.</summary>
    [Export] public IntRange? OpportunisticCount { get; private set; }

    /// <summary>Inclusive node-count range per alternate route. The composer tries first the count whose rooms best span the anchors' gap, so a wider range lets more gaps close without a corridor. Null leaves it to the generator default.</summary>
    [Export] public IntRange? Length { get; private set; }

    /// <summary>Minimum spine separation (DistanceFromSource gap) between a guaranteed loop's divergence X and rejoin Y. <c>&gt;= 2</c> keeps the loop non-degenerate (avoids a 1-segment loop). It is counted along the main path. The Inspector tells you when no main path can hold the guaranteed loops at this separation.</summary>
    [Export(PropertyHint.Range, "1,16,or_greater")] public int MinAnchorSeparation { get; private set; } = 2;

    /// <summary>
    ///     MAXIMUM spine separation between a loop's divergence X and rejoin Y. Caps how far apart the
    ///     anchors can be so the route can actually SPAN the gap and close on the grid — a far-apart
    ///     anchor pair handed a short route produces a cycle that passes topology but cannot embed
    ///     (NoBinding), forcing a re-roll. <c>0</c> = unbounded (legacy behavior). Set it near the route
    ///     <see cref="Length" /> Max so committed loops are always closable.
    /// </summary>
    [Export(PropertyHint.Range, "0,16,or_greater")] public int MaxAnchorSeparation { get; private set; }

    /// <summary>SOFT biases scoring how attractive a node is as a route ENDPOINT (divergence X / rejoin Y; see <see cref="EndpointWeight" />). A distinct family from <see cref="Weights" /> (room-selection placement scoring). Empty slots dropped by <see cref="EffectiveAttachmentWeights" />.</summary>
    [ExportGroup("Placement Rules")]
    [Export] public Godot.Collections.Array<EndpointWeight?> AttachmentWeights { get; private set; } = new();

    /// <summary>Structure-local HARD filters for route placements (combined with global constraints). Empty slots dropped by <see cref="EffectiveConstraints" />.</summary>
    [Export] public Godot.Collections.Array<SlotConstraint?> Constraints { get; private set; } = new();

    /// <summary>Structure-local SOFT biases for route placements (combined with global weights). Empty slots dropped by <see cref="EffectiveWeights" />.</summary>
    [Export] public Godot.Collections.Array<SlotWeight?> Weights { get; private set; } = new();

    /// <summary>Null-filtered view of <see cref="AttachmentWeights" />, recomputed per read.</summary>
    public IReadOnlyList<EndpointWeight> EffectiveAttachmentWeights =>
        this.AttachmentWeights.Where(w => w != null).Cast<EndpointWeight>().ToList();

    /// <summary>Null-filtered view of <see cref="Constraints" />, recomputed per read.</summary>
    public IReadOnlyList<SlotConstraint> EffectiveConstraints =>
        this.Constraints.Where(c => c != null).Cast<SlotConstraint>().ToList();

    /// <summary>Null-filtered view of <see cref="Weights" />, recomputed per read.</summary>
    public IReadOnlyList<SlotWeight> EffectiveWeights =>
        this.Weights.Where(w => w != null).Cast<SlotWeight>().ToList();

    /// <inheritdoc />
    public string[] GetResourceConfigurationWarnings()
    {
        var faults = new[]
            {
                this.GuaranteedCount?.CountFault("Guaranteed Count"),
                this.OpportunisticCount?.CountFault("Opportunistic Count"),
                this.Length?.CountFault(nameof(this.Length)),
            }
            .OfType<string>()
            .ToList();
        if (this.MaxAnchorSeparation > 0 && this.MaxAnchorSeparation < this.MinAnchorSeparation)
        {
            faults.Add($"'Max Anchor Separation' ({this.MaxAnchorSeparation}) is below 'Min Anchor Separation' " +
                       $"({this.MinAnchorSeparation}), so no two rooms can end a loop. Raise it, or set 0 for no limit.");
        }

        return faults.ToArray();
    }

    #region Test Helpers
#if TOOLS
    internal void SetGuaranteedCount(IntRange? value) => this.GuaranteedCount = value;
    internal void SetConnectorPolicy(ConnectorPolicy value) => this.ConnectorPolicy = value;
    internal void SetMaxConnectorLengthCells(int value) => this.MaxConnectorLengthCells = value;
    internal void SetOpportunisticCount(IntRange? value) => this.OpportunisticCount = value;
    internal void SetLength(IntRange? value) => this.Length = value;
    internal void SetMinAnchorSeparation(int value) => this.MinAnchorSeparation = value;
    internal void SetMaxAnchorSeparation(int value) => this.MaxAnchorSeparation = value;
    internal void SetAttachmentWeights(Godot.Collections.Array<EndpointWeight?> value) => this.AttachmentWeights = value;
    internal void SetConstraints(Godot.Collections.Array<SlotConstraint?> value) => this.Constraints = value;
    internal void SetWeights(Godot.Collections.Array<SlotWeight?> value) => this.Weights = value;
#endif
    #endregion
}
