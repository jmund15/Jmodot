namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     SOFT loop-end bias toward rooms no loop ends at yet, so the loops of a floor hang in different places:
///     <c>weight = 1 + Bonus</c> for such a room. It goes in the attachment weights of the loops.
/// </summary>
[GlobalClass, Tool]
public sealed partial class SpreadLoopsWeight : EndpointWeight
{
    /// <summary>How much more likely a room without a loop is as a loop end: 0 changes nothing.</summary>
    [Export(PropertyHint.Range, "0,32")]
    public int Bonus { get; set; } = 8;

    public override bool RequiresMetrics => false;

    public override int Weight(IGraphNode node, EndpointRole role, IGraphView g)
        => g.Edges.Any(edge => edge.Provenance.Kind == EdgeProvenanceKind.Loop
                               && (edge.From.Id == node.Id || edge.To.Id == node.Id))
            ? 1
            : Math.Max(1, 1 + this.Bonus);
}
