namespace Jmodot.Core.Stats;

using Core.Modifiers.CalculationStrategies;
using GColl = Godot.Collections;
using Jmodot.Implementation.Modifiers.CalculationStrategies;

/// <summary>
///     The stats a creature or spell starts with.
/// </summary>
[GlobalClass, Tool]
public partial class EntityStatSheet : Resource
{
    /// <summary>
    /// Optional parent stat sheet. Attributes from the base are inherited,
    /// and any attributes defined in this sheet will override the base values.
    /// </summary>
    [Export]
    public EntityStatSheet? BaseStatSheet { get; private set; }

    /// <summary>The stats a creature or spell starts with, each with its base value. A value here replaces the base sheet's value for the same stat.</summary>
    [ExportGroup("Universal Attributes")]
    [Export]
    public GColl.Dictionary<Attribute, Variant> UniversalAttributes { get; private set; } = new();

    // a separate dictionary to explicitly assign strategies.
    // we can't export templatized interfaces/resources, so for now the user just has to ensure that they're importing a valid Calulation Strategy
    /// <summary>A special way of adding up one stat's modifiers. A stat left out uses the normal way for its kind of value.</summary>
    [Export]
    public GColl.Dictionary<Attribute, Resource> UniversalAttributeStrategies { get; private set; } = new();
}
