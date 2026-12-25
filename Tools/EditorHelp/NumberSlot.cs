namespace Jmodot.Tools.EditorHelp;

using System;
using Godot;
using Jmodot.Core.Combat.EffectDefinitions;
using Attribute = Jmodot.Core.Stats.Attribute;

/// <summary>
/// What the number row reads from and writes to a slot typed <see cref="BaseFloatValueDefinition"/> or
/// <see cref="BaseIntValueDefinition"/>: a plain number is a constant definition, a number with a stat is an
/// attribute definition whose number applies when the stat is missing.
/// </summary>
/// <remarks>
/// A write returns a new Resource and leaves the old one as it was, because the editor's undo puts the old
/// one back, and because a Resource shared with another slot or an inherited scene must keep its value.
/// </remarks>
public static class NumberSlot
{
    public readonly record struct Content(double Number, Attribute? Stat);

    /// <summary>True for a slot typed as one of the two number definitions, which is what the row can fill.</summary>
    public static bool IsNumberSlot(Variant.Type type, PropertyHint hint, string hintString, out bool wholeNumber)
    {
        wholeNumber = hintString == nameof(BaseIntValueDefinition);
        return type == Variant.Type.Object && hint == PropertyHint.ResourceType
               && (wholeNumber || hintString == nameof(BaseFloatValueDefinition));
    }

    /// <summary>
    /// True when a number and a stat say all there is to say about the slot. A richer definition, and one kept
    /// in its own file, stay with the ordinary Resource row.
    /// </summary>
    public static bool CanShow(Resource? slot)
        => slot == null || (TryRead(slot, out _) && (slot.ResourcePath.Length == 0 || slot.ResourcePath.Contains("::")));

    public static bool TryRead(Resource? slot, out Content content)
    {
        Content? read = slot switch
        {
            ConstantFloatDefinition number => new Content(number.Value, null),
            ConstantIntDefinition number => new Content(number.Value, null),
            AttributeFloatDefinition stat => new Content(stat.DefaultValue, stat.SourceAttribute),
            AttributeIntDefinition stat => new Content(stat.DefaultValue, stat.SourceAttribute),
            _ => null,
        };
        content = read ?? default;
        return read != null;
    }

    /// <summary>The slot's next value. It keeps the name an author gave <paramref name="slot"/>.</summary>
    public static Resource Write(Resource? slot, bool wholeNumber, Content content)
    {
        Resource next = (wholeNumber, content.Stat) switch
        {
            (true, null) => new ConstantIntDefinition(ToWhole(content.Number)),
            (true, { } stat) => new AttributeIntDefinition(stat, ToWhole(content.Number)),
            (false, null) => new ConstantFloatDefinition((float)content.Number),
            (false, { } stat) => new AttributeFloatDefinition(stat, (float)content.Number),
        };
        if (slot != null)
        {
            next.ResourceName = slot.ResourceName;
            next.ResourceLocalToScene = slot.ResourceLocalToScene;
        }
        return next;
    }

    private static int ToWhole(double number) => (int)Math.Clamp(Math.Round(number), int.MinValue, int.MaxValue);
}
