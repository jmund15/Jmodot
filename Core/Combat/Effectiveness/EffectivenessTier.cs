namespace Jmodot.Core.Combat.Effectiveness;

/// <summary>
/// Player-facing label for a resolved effectiveness magnitude. Four tiers; the boundary
/// thresholds (0.0, 1.0) are semantically anchored and are NOT tunable content — 0.0 is the
/// absolute-immunity signal (Invariant 20) and 1.0 is the identity/unscaled neutral anchor.
/// </summary>
public enum EffectivenessTier
{
    Immune = 0,
    Resisted = 1,
    Neutral = 2,
    Effective = 3,
}

/// <summary>
/// Labels a resolved effectiveness scale as a player-facing <see cref="EffectivenessTier"/>.
/// Pure read over the shipped resolver's float output — no state, no Godot allocation.
/// </summary>
public static class EffectivenessTierMapper
{
    /// <summary>
    /// Maps a resolved effectiveness scale to its tier: <c>0.0 → Immune</c> (the Invariant-20
    /// immunity signal), then a symmetric 1e-4 band around the 1.0 identity anchor labels
    /// <c>Neutral</c>, below it <c>Resisted</c> and above it <c>Effective</c>. Negative input is OUT of domain — <see cref="EffectivenessAlgorithm.Resolve"/>
    /// never returns negative (Invariant 11) — so a negative scale is guarded as
    /// <see cref="EffectivenessTier.Immune"/> (the least-harmful label) rather than left unhandled.
    /// </summary>
    public static EffectivenessTier TierOf(float scale)
    {
        if (scale <= 0f) { return EffectivenessTier.Immune; }
        // Resolve() multiplies one factor per winning entry, so offsetting rows land a few ULPs off
        // 1.0; an exact test would label a genuinely-neutral hit Resisted or Effective.
        const float neutralEpsilon = 1e-4f;
        if (scale < 1f - neutralEpsilon) { return EffectivenessTier.Resisted; }
        if (scale <= 1f + neutralEpsilon) { return EffectivenessTier.Neutral; }
        return EffectivenessTier.Effective;
    }
}
