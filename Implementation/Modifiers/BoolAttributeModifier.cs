namespace Jmodot.Core.Modifiers;

using Jmodot.Core.Modifiers.StageRules;

/// <summary>
///     Resource for modifying a bool value. Defaults to an override fold (highest-priority value wins).
/// </summary>
[GlobalClass, Tool]
public partial class BoolAttributeModifier : AttributeModifier, IBoolModifier
{
    /// <summary>The value this modifier sets the stat to.</summary>
    [Export] public bool Value { get; private set; }

    /// <summary>How this combines with other modifiers of the stat. Empty makes the modifier be ignored, with a warning in the log.</summary>
    [Export] public BoolModifierStageRule? StageRule { get; private set; }

    public BoolAttributeModifier()
    {
        StageRule = new BoolOverrideStageRule();
    }

    public BoolAttributeModifier(bool value, int priority) : this()
    {
        Value = value;
        Priority = priority;
    }
}
