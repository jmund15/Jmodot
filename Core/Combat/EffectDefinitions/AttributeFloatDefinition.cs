namespace Jmodot.Core.Combat.EffectDefinitions;

using Jmodot.Core.Shared.Attributes;
using Stats;

/// <summary>
/// A float value definition that pulls its value directly from a single attribute.
/// Use when the value is entirely determined by a stat (e.g., damage = player's Attack stat).
/// </summary>
[GlobalClass, Tool]
public partial class AttributeFloatDefinition : BaseFloatValueDefinition
{
    /// <summary>
    /// The attribute to read the value from.
    /// </summary>
    [Export, RequiredExport] public Attribute SourceAttribute { get; set; } = null!;

    /// <summary>
    /// The value to return if stats are unavailable or the attribute is not set.
    /// </summary>
    [Export] public float DefaultValue { get; set; } = 0f;

    /// <summary>
    /// Holds the stat inside its attribute's own range, for a stat whose effect stops there (a body that grows to
    /// double and no further). Off, or on an attribute with no range, the raw stat is read. The default is never touched.
    /// </summary>
    [Export] public bool WithinRange { get; set; }

    public AttributeFloatDefinition() { }

    public AttributeFloatDefinition(Attribute attribute, float defaultValue = 0f)
    {
        SourceAttribute = attribute;
        DefaultValue = defaultValue;
    }

    public override float ResolveFloatValue(IStatProvider? stats)
    {
        if (stats == null || SourceAttribute == null)
        {
            return DefaultValue;
        }

        float value = stats.GetStatValue(SourceAttribute, DefaultValue);
        return WithinRange && SourceAttribute.HasRange
            ? Mathf.Clamp(value, SourceAttribute.MinValue, SourceAttribute.MaxValue)
            : value;
    }
}
