namespace Jmodot.Core.Visual.Animation.Variants;

/// <summary>
/// The single answer to "which of N authored variants plays this time?" — one selection family for
/// every consumer: a clip label, a spawned one-shot, a slot's scene pool.
/// </summary>
/// <remarks>
/// MUST be pure. One instance of this <c>.tres</c> serves every consumer and every
/// play, so any internal counter would interleave across all of them. Everything a decision needs
/// arrives through <see cref="VariantContext"/>.
/// </remarks>
[GlobalClass, Tool]
public abstract partial class VariantSelector : Resource
{
    /// <summary>
    /// Returns the index of the variant to present, always within
    /// <c>[0, context.VariantCount)</c> — or 0 when nothing is authored.
    /// </summary>
    public abstract int Select(in VariantContext context);
}
