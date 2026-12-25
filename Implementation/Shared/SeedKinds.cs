namespace Jmodot.Implementation.Shared;

/// <summary>
/// Framework-level seed-derivation kinds — the canonical key strings for combat/AI
/// lineage segments shared across games built on Jmodot. Each <c>const</c> carries a
/// <see cref="SeedStreamKeyAttribute"/> whose key equals the const's own value, so a
/// single reflective sweep can enforce key uniqueness across this registry and the
/// consumer-side stream registry without a parallel attribute.
/// <para>
/// Consume the const directly at derivation sites (e.g.
/// <c>SeedManager.DeriveChild(parentSeed, SeedKinds.Hit, hitIndex)</c>); the attribute
/// exists for the reflective uniqueness sweep, not for runtime lookup.
/// </para>
/// </summary>
public static class SeedKinds
{
    [SeedStreamKey("run")] public const string Run = "run";
    [SeedStreamKey("attack")] public const string Attack = "attack";
    [SeedStreamKey("spawn")] public const string Spawn = "spawn";
    [SeedStreamKey("hit")] public const string Hit = "hit";
    [SeedStreamKey("crit")] public const string Crit = "crit";
    [SeedStreamKey("knockback")] public const string Knockback = "knockback";
    [SeedStreamKey("status_spread")] public const string StatusSpread = "status_spread";
    [SeedStreamKey("reaction")] public const string Reaction = "reaction";
    [SeedStreamKey("spread")] public const string Spread = "spread";

    // AI component-kind segments — each AI consumer derives DeriveChild(entitySeed, <kind>)
    // for a statistically-isolated per-consumer stream off the agent's entity seed.
    [SeedStreamKey("selector")] public const string Selector = "selector";
    [SeedStreamKey("utility_selector")] public const string UtilitySelector = "utility_selector";
    [SeedStreamKey("wander")] public const string Wander = "wander";
    [SeedStreamKey("sine_lateral")] public const string SineLateral = "sine_lateral";
    [SeedStreamKey("steering_noise")] public const string SteeringNoise = "steering_noise";
    [SeedStreamKey("composite_consideration")] public const string CompositeConsideration = "composite_consideration";
    [SeedStreamKey("zone_shape")] public const string ZoneShape = "zone_shape";
    [SeedStreamKey("movement_quirk")] public const string MovementQuirk = "movement_quirk";

    // One kind per same-entity consumer: an entity-scoped stream is deterministic in (entity seed, kind) alone, so
    // two consumers on one entity that shared a kind would draw the identical sequence.
    [SeedStreamKey("attachment_place")] public const string AttachmentPlace = "attachment_place";
    [SeedStreamKey("attachment_fling")] public const string AttachmentFling = "attachment_fling";
    [SeedStreamKey("attachment_shed")] public const string AttachmentShed = "attachment_shed";

    [SeedStreamKey("random_time_limit")] public const string RandomTimeLimit = "random_time_limit";
    [SeedStreamKey("dither")] public const string Dither = "dither";
    [SeedStreamKey("cadence_phase")] public const string CadencePhase = "cadence_phase";
    [SeedStreamKey("lag")] public const string Lag = "lag";
    [SeedStreamKey("probability_to_run")] public const string ProbabilityToRun = "probability_to_run";
    [SeedStreamKey("orbit_goal")] public const string OrbitGoal = "orbit_goal";
    [SeedStreamKey("orbit_direction")] public const string OrbitDirection = "orbit_direction";

    // A body split off an existing one derives from its parent's entity seed plus its ordinal, so
    // several fragments promoting in one frame diverge from the parent and from each other.
    [SeedStreamKey("progeny")] public const string Progeny = "progeny";

    // A segmented body's units derive from their head's entity seed plus their place in the chain.
    [SeedStreamKey("segment")] public const string Segment = "segment";
}
