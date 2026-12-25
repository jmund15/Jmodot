namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using Godot;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     SOFT placement bias toward one kind of room, corridors or main rooms: <c>weight = 1 + Bonus</c> for a room of
///     <see cref="Role" />. In the global weights it acts on the whole floor; in one part's weights, on that part.
/// </summary>
[GlobalClass, Tool]
public sealed partial class RoleWeight : SlotWeight
{
    /// <summary>The kind of room this makes more likely.</summary>
    [Export] public TemplateRole Role { get; set; } = TemplateRole.Connector;

    /// <summary>How much more likely: 0 changes nothing, 1 makes such a room twice as likely.</summary>
    [Export(PropertyHint.Range, "0,32")]
    public int Bonus { get; set; } = 3;

    public override bool RequiresMetrics => false;

    public override int Weight(in Placement p, IGraphView g)
        => p.Template.Role == this.Role ? Math.Max(1, 1 + this.Bonus) : 1;
}
