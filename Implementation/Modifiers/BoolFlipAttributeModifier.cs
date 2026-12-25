namespace Jmodot.Core.Modifiers;

using Jmodot.Core.Modifiers.StageRules;

/// <summary>
///     Resource for flipping an attribute's bool value. Folds via a flip stage (toggles once per modifier);
///     <see cref="Value" /> is unused by the flip rule but present to satisfy the IBoolModifier contract.
/// </summary>
[GlobalClass, Tool]
public partial class BoolFlipAttributeModifier : AttributeModifier, IBoolModifier
{
    public bool Value => false;

    /// <summary>How this combines with other modifiers of the stat. Empty makes the modifier be ignored, with a warning in the log.</summary>
    [Export] public BoolModifierStageRule? StageRule { get; private set; }

    public BoolFlipAttributeModifier()
    {
        StageRule = new BoolFlipStageRule();
    }

    public BoolFlipAttributeModifier(int priority) : this()
    {
        Priority = priority;
    }
}
