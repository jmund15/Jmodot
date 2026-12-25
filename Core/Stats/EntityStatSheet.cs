namespace Jmodot.Core.Stats;

using Mechanics;
using Core.Modifiers.CalculationStrategies;
using GColl = Godot.Collections;
using Jmodot.Implementation.Modifiers.CalculationStrategies;

/// <summary>
///     A comprehensive, data-driven "character sheet" that acts as a library of all available
///     movement capabilities for an actor. It allows a State Machine/Behavior Tree to dynamically select the
///     correct physics data for its current state and actions.
/// </summary>
[GlobalClass, Tool]
public partial class EntityStatSheet : Resource
{
    /// <summary>
    /// Optional parent stat sheet. Attributes from the base are inherited,
    /// and any attributes defined in this sheet will override the base values.
    /// </summary>
    [Export]
    public EntityStatSheet BaseStatSheet { get; private set; }

    [ExportGroup("Universal Attributes")]
    // The dictionary holds the raw base value.
    /// <summary>The stats a creature or spell starts with, each with its base value. A value here replaces the base sheet's value for the same stat.</summary>
    [Export]
    public GColl.Dictionary<Attribute, Variant> UniversalAttributes { get; private set; } = new();

    // a separate dictionary to explicitly assign strategies.
    // we can't export templatized interfaces/resources, so for now the user just has to ensure that they're importing a valid Calulation Strategy
    /// <summary>A special way of adding up one stat's modifiers. A stat left out uses the normal way for its kind of value.</summary>
    [Export]
    public GColl.Dictionary<Attribute, Resource> UniversalAttributeStrategies { get; private set; } = new();

    /// <summary>
    ///     A list of all mechanics (like jumps or dashes) this character is capable of performing.
    ///     A State Machine will query this list to find the data for a specific mechanic.
    /// </summary>
    [ExportGroup("Mechanic Library")]
    [Export]
    public GColl.Dictionary<MechanicType, MechanicData> MechanicLibrary { get; private set; } = new();
}
