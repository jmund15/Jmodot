namespace Jmodot.Implementation.Visual.Animation.Variants;

using Jmodot.Core.Visual.Animation.Variants;

/// <summary>
/// Uniform pick from the caller-supplied roll — the behaviour every one-shot variant pool had
/// before selection became a seam. Ignores <c>VariationIndex</c> entirely.
/// </summary>
[GlobalClass, Tool]
public partial class RandomVariantSelector : VariantSelector
{
    public override int Select(in VariantContext context)
    {
        if (context.VariantCount <= 0)
        {
            return 0;
        }

        // A roll outside the [0,1) contract must clamp to a valid row, never index past the end.
        int index = (int)(Mathf.Clamp(context.Roll, 0f, 1f) * context.VariantCount);
        return Mathf.Min(index, context.VariantCount - 1);
    }
}
