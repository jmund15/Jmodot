namespace Jmodot.Implementation.Visual.Animation.Variants;

using Jmodot.Core.Visual.Animation.Variants;

/// <summary>
/// Deterministic round-robin: play N presents row N mod count. Pairs with a
/// supplier that advances <c>VariationIndex</c> per spawn, so consecutive shots read as a
/// deliberate sequence rather than a random spray.
/// </summary>
[GlobalClass, Tool]
public partial class CycleVariantSelector : VariantSelector
{
    public override int Select(in VariantContext context)
    {
        if (context.VariantCount <= 0)
        {
            return 0;
        }

        // C# % keeps the dividend's sign, so a negative ordinal would yield a negative row index.
        return ((context.VariationIndex % context.VariantCount) + context.VariantCount) % context.VariantCount;
    }
}
