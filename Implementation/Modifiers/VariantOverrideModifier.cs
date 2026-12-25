namespace Jmodot.Implementation.Modifiers;

using Jmodot.Core.Modifiers;
using Jmodot.Core.Modifiers.StageRules;

/// <summary>
/// A general-purpose modifier that directly overrides the value of any Variant stat.
/// Its effect is determined by its Priority relative to other override modifiers.
/// </summary>
[GlobalClass, Tool]
public partial class VariantOverrideModifier : AttributeModifier, IVariantModifier
{
    /// <summary>The value this modifier puts in place of the stat.</summary>
    [Export] public Variant Value { get; private set; }

    /// <summary>How this combines with other modifiers of the stat. Empty makes the modifier be ignored, with a warning in the log.</summary>
    [Export] public VariantModifierStageRule? StageRule { get; private set; }

    public VariantOverrideModifier()
    {
        StageRule = new VariantOverrideStageRule();
    }
}
