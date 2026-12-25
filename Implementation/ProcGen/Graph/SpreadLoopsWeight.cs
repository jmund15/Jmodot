namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     SOFT loop-end bias toward rooms no loop ends at yet, which favours loops that hang in different places:
///     <c>weight = 1 + Bonus</c> for such a room. It goes in the attachment weights of the loops.
/// </summary>
[GlobalClass, Tool]
public sealed partial class SpreadLoopsWeight : EndpointWeight
{
    /// <summary>Extra weight for a room no loop ends at yet; 0 favours none. Any loop-end weight in the list, even at 0, also draws the ends among all pairs a loop can reach instead of taking the shortest corridor first, which can lay fewer extra loops.</summary>
    [Export(PropertyHint.Range, "0,32")]
    public int Bonus { get; set; } = 8;

    public override bool RequiresMetrics => false;

    public override int Weight(IGraphNode node, EndpointRole role, IGraphView g)
        => g.Edges.Any(edge => edge.Provenance.Kind == EdgeProvenanceKind.Loop
                               && (edge.From.Id == node.Id || edge.To.Id == node.Id))
            ? 1
            : Math.Max(1, 1 + this.Bonus);
}
