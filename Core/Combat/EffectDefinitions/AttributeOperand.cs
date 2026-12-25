namespace Jmodot.Core.Combat.EffectDefinitions;

using Jmodot.Core.Shared.Attributes;
using Stats;

/// <summary>
/// A pair of an Attribute and an AttributeOperation — one operand of a <see cref="ModifiedFloatDefinition"/>,
/// defining how that attribute modifies the value.
/// </summary>
[GlobalClass, Tool]
public partial class AttributeOperand : Resource
{
    /// <summary>The stat that changes the number.</summary>
    [Export, RequiredExport] public Attribute Attribute { get; set; } = null!;
    /// <summary>How that stat changes the number: added to it, multiplied into it, or put in its place.</summary>
    [Export] public AttributeOperation Operation { get; set; } = AttributeOperation.Add;
}
