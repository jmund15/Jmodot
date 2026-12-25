namespace Jmodot.Core.Visual.Animation.Variants;

/// <summary>
/// Everything a <see cref="VariantSelector"/> is allowed to read. Passed by <c>in</c> so the
/// selector can stay a shared, stateless <c>.tres</c>: the per-play index and the per-play roll
/// both arrive from the caller instead of being owned by the selector.
/// </summary>
/// <param name="VariationIndex">
/// The caller's ordinal for this play. May be negative or
/// exceed <paramref name="VariantCount"/>; selectors normalize.
/// </param>
/// <param name="VariantCount">How many variants the consumer actually authored. Zero is legal.</param>
/// <param name="Roll">
/// Caller-supplied random draw in [0,1). A parameter rather than an owned RNG so selectors stay
/// pure-CLR testable and deterministic-by-caller.
/// </param>
public readonly record struct VariantContext(int VariationIndex, int VariantCount, float Roll);
