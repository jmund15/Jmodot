namespace Jmodot.Core.Combat.EffectDefinitions;

using Jmodot.Core.Shared.Attributes;
using Stats;

/// <summary>
/// A part's own number, with every bonus to a stat added on top. The stat's own base is not read, so the same part
/// starts from the same number whoever carries it. Use <see cref="AttributeFloatDefinition"/> when the number on the
/// carrier's sheet is the part's number.
/// </summary>
[GlobalClass, Tool]
public partial class OwnBaseFloatDefinition : BaseFloatValueDefinition
{
    /// <summary>This part's own number, before any bonus.</summary>
    [Export] public float OwnBase { get; set; }

    /// <summary>The stat whose bonuses apply: flat ones, percent ones and the rest, as they would to the stat itself.</summary>
    [Export, RequiredExport] public Attribute SourceAttribute { get; set; } = null!;

    public OwnBaseFloatDefinition() { }

    public OwnBaseFloatDefinition(float ownBase, Attribute attribute)
    {
        OwnBase = ownBase;
        SourceAttribute = attribute;
    }

    public override float ResolveFloatValue(IStatProvider? stats)
        => stats == null || SourceAttribute == null ? OwnBase : stats.ApplyModifiers(SourceAttribute, OwnBase);
}
