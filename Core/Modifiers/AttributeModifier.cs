namespace Jmodot.Core.Modifiers;

using Godot.Collections;
using Jmodot.Core.Stats;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Shared.GodotExceptions;
using StatAttribute = Jmodot.Core.Stats.Attribute;

/// <summary>
///     Authoring-side base for every modifier a StatController can hold. Exists so an [Export] can be typed
///     against the family (Godot's New menu then lists only the concrete modifiers); the behavioral contract
///     stays on <see cref="IModifier{T}" /> and <see cref="ITaggableModifier" />. Carries the members every
///     concrete modifier shares: <see cref="Priority" /> and the cancel/context tag arrays.
/// </summary>
[GlobalClass, Tool]
public abstract partial class AttributeModifier : Resource, ITaggableModifier
{
    /// <summary>Which modifier goes first: higher before lower. Among overrides of one stat, the highest wins.</summary>
    [Export] public int Priority { get; protected set; }

    /// <summary>Names for this modifier, so that another modifier can cancel it.</summary>
    [ExportGroup("EffectTags & Cancellation")]
    [Export] public Array<string> EffectTags { get; protected set; } = new();
    /// <summary>Switches off every modifier on the same stat that carries one of these effect tags.</summary>
    [Export] public Array<string> CancelsEffectTags { get; protected set; } = new();
    /// <summary>Names this modifier puts on the stat while it is active, for other modifiers to require.</summary>
    [Export] public Array<string> ContextTags { get; protected set; } = new();
    /// <summary>This modifier only counts while a modifier on the same stat gives at least one of these context tags. Empty always counts.</summary>
    [Export] public Array<string> RequiredContextTags { get; protected set; } = new();

    /// <summary>
    /// Narrows an authored untyped resource to an attribute modifier. Returns null and warns when the resource or the attribute is null.
    /// </summary>
    /// <exception cref="ResourceConfigurationException"><paramref name="resource"/> is another resource type.</exception>
    public static AttributeModifier? FromUntyped(Resource? resource, StatAttribute? attribute, object context)
    {
        if (attribute is null)
        {
            JmoLogger.Warning(context,
                "Cannot narrow modifier: the target attribute is null. Check for stripped ext_resources in any .tres that authors this modifier slot.");
            return null;
        }

        if (resource is null)
        {
            JmoLogger.Warning(context,
                $"Cannot narrow modifier for '{attribute.AttributeName}': incoming resource is null. Check for stripped sub_resources in any .tres that exports this attribute.");
            return null;
        }

        if (resource is AttributeModifier modifier)
        {
            return modifier;
        }

        throw JmoLogger.LogAndRethrow(new ResourceConfigurationException(
                $"Resource of type {resource.GetType().Name} ('{resource.ResourceName}') is not an {nameof(AttributeModifier)} and cannot be applied to '{attribute.AttributeName}'.",
                resource),
            context);
    }
}
