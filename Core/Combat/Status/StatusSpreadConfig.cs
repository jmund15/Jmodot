namespace Jmodot.Core.Combat.Status;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Identification;
using Jmodot.Implementation;
using Jmodot.Implementation.Combat;
using Jmodot.Implementation.Combat.Status;
using Jmodot.Implementation.Health;
using Jmodot.Implementation.Shared;
using GCol = Godot.Collections;

/// <summary>
/// Designer-tunable contagion config for any <see cref="StatusRunner"/>. When attached
/// (via <see cref="StatusRunner.SpreadConfig"/>), the host's <see cref="Implementation.Combat.StatusEffectComponent"/>
/// periodically calls <see cref="TryEvaluate"/> to decide whether to spawn a sibling
/// instance of the same status type on a nearby qualifying target.
///
/// All decision logic + filtering rules live HERE on the Resource — runner only carries
/// per-instance state, component only drives the loop. Future SpreadConfig variants encapsulate
/// their rules without modifying StatusRunner or StatusEffectComponent.
/// </summary>
[GlobalClass, Tool]
public partial class StatusSpreadConfig : Resource
{
    /// <summary>
    /// Per-evaluation chance to attempt a spread (rolled once per evaluation tick).
    /// Combined with <see cref="ChanceFalloffByGeneration"/> if set.
    /// </summary>
    [ExportGroup("Chance & Timing")]
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float ChancePerEvaluation { get; private set; } = 0.20f;

    /// <summary>
    /// Seconds between consecutive spread evaluations for a single runner. The component's
    /// per-physics-tick driver advances each runner's accumulator and triggers an evaluation when
    /// the accumulator crosses this threshold (overshoot is preserved so cadence doesn't drift
    /// on slow frames). Per-config, not global — a fast-spreading panic and a slow burn can
    /// coexist on the same entity with different cadences.
    /// </summary>
    [Export(PropertyHint.Range, "0.05,30,0.05")]
    public float EvaluationInterval { get; private set; } = 1.0f;

    /// <summary>
    /// World-units radius the component queries for candidates around the host's target. A jump also needs a
    /// clear line: walls that block sight block the status, though a wall can itself catch it.
    /// </summary>
    [ExportGroup("Range & Targets")]
    [Export(PropertyHint.Range, "0.5,50,0.1,suffix:m")]
    public float Range { get; private set; } = 2.5f;

    /// <summary>
    /// Physics layer mask the spatial query intersects. Default 0xFFFFFFFF queries all
    /// layers — designers should tighten to combat-only layers per project to avoid
    /// querying world geometry, props, projectiles, and UI shapes.
    /// </summary>
    [Export(PropertyHint.Layers3DPhysics)]
    public uint SpreadCollisionMask { get; private set; } = uint.MaxValue;

    /// <summary>
    /// Maximum number of new targets infected in a single evaluation. With many candidates
    /// in range, only this many will be chosen at random.
    /// </summary>
    [Export(PropertyHint.Range, "1,32,1")]
    public int MaxTargetsPerEvaluation { get; private set; } = 1;

    /// <summary>
    /// Maximum spread generation. Generation 0 = primary; 1..MaxGenerations-1 = spread.
    /// At gen >= MaxGenerations, evaluation always returns false (hard fizzle gate).
    /// </summary>
    [ExportGroup("Generation Control")]
    [Export(PropertyHint.Range, "1,32,1")]
    public int MaxGenerations { get; private set; } = 3;

    /// <summary>
    /// Optional curve that scales <see cref="ChancePerEvaluation"/> by the generation ratio
    /// (host.SpreadGeneration / MaxGenerations, normalized to [0,1]). Use to reduce probability
    /// at later generations so the contagion fizzles. The curve is also bypassed when
    /// <see cref="MaxGenerations"/> &lt;= 0 (degenerate case — no normalization possible).
    /// Null = no falloff.
    /// </summary>
    [Export] public Curve? ChanceFalloffByGeneration { get; private set; }

    /// <summary>
    /// Total cap on evaluation attempts per runner over its lifetime. -1 = unlimited.
    /// Use to bound contagion budget independent of duration (e.g., a 5s burn that should
    /// only attempt to spread 4 times regardless of tick rate).
    /// </summary>
    [Export(PropertyHint.Range, "-1,1000,1")]
    public int MaxEvaluations { get; private set; } = -1;

    /// <summary>
    /// Who can catch it: a candidate qualifies when its identity is, or descends from, any one of these.
    /// Empty = anything with a status component.
    /// </summary>
    [ExportGroup("Candidate Filters")]
    [Export] public GCol.Array<Category> TargetCategories { get; private set; } = new();

    /// <summary>
    /// Tags that DISQUALIFY a candidate. If a candidate's StatusEffectComponent already has
    /// any of these tags, it is filtered out. Use to prevent self-reinfection (e.g., a target
    /// already burning shouldn't be a spread candidate).
    /// </summary>
    [Export] public GCol.Array<CombatTag> ExcludeIfPresent { get; private set; } = new();

    /// <summary>
    /// Decides whether a spread evaluation should fire and pick targets.
    /// All decision logic lives here so future SpreadConfig variants encapsulate their rules
    /// without changing the runner or component.
    /// </summary>
    public bool TryEvaluate(StatusRunner host, IEnumerable<ICombatant> nearbyCandidates, out List<ICombatant> picks)
    {
        picks = new List<ICombatant>();

        if (!ShouldFireByGeneration(host.SpreadGeneration)) { return false; }

        float effectiveChance = GetEffectiveChance(host.SpreadGeneration);
        // Per-runner roll source (replaces the old per-config _rng that cross-stomped runners sharing one
        // .tres — arch_rule_resource_config_runtime_split). One JmoRng per evaluation: same instance for
        // the chance roll and every pick draw.
        var rng = host.NextSpreadEvalRng();
        if (rng.GetRndFloat() >= effectiveChance) { return false; }

        var candidates = FilterCandidates(nearbyCandidates);
        if (candidates.Count == 0) { return false; }

        for (int i = 0; i < MaxTargetsPerEvaluation && candidates.Count > 0; i++)
        {
            int idx = rng.GetRndInt(candidates.Count);
            picks.Add(candidates[idx]);
            candidates.RemoveAt(idx);
        }
        return picks.Count > 0;
    }

    /// <summary>
    /// True when the generation gate allows a fire (<paramref name="currentGeneration"/> &lt;
    /// <see cref="MaxGenerations"/>).
    /// </summary>
    public bool ShouldFireByGeneration(int currentGeneration)
        => currentGeneration < MaxGenerations;

    /// <summary>
    /// True when the runner's evaluation count is below <see cref="MaxEvaluations"/>
    /// (or the cap is disabled with -1).
    /// </summary>
    public bool CanEvaluate(int currentEvaluationCount)
        => MaxEvaluations < 0 || currentEvaluationCount < MaxEvaluations;

    /// <summary>
    /// Effective per-evaluation chance after applying the falloff curve.
    /// </summary>
    public float GetEffectiveChance(int currentGeneration)
    {
        if (ChanceFalloffByGeneration == null || MaxGenerations <= 0)
        {
            return ChancePerEvaluation;
        }

        float t = Mathf.Clamp((float)currentGeneration / MaxGenerations, 0f, 1f);
        float falloff = ChanceFalloffByGeneration.Sample(t);
        return ChancePerEvaluation * falloff;
    }

    /// <summary>
    /// Applies category + exclude-tag filters.
    /// </summary>
    public List<ICombatant> FilterCandidates(IEnumerable<ICombatant> candidates)
    {
        var result = new List<ICombatant>();
        foreach (var candidate in candidates)
        {
            if (candidate == null) { continue; }
            if (IsDead(candidate)) { continue; }
            if (TargetCategories.Count > 0 && !MatchesCategory(candidate)) { continue; }
            if (ExcludeIfPresent.Count > 0 && HasAnyExcludedTag(candidate)) { continue; }
            result.Add(candidate);
        }
        return result;
    }

    // A dead body left in the scene (a broken wall) takes no status, so picking it wastes the jump.
    private static bool IsDead(ICombatant candidate)
        => candidate.Blackboard != null
           && candidate.Blackboard.TryGet<HealthComponent>(Implementation.AI.BB.BBDataSig.HealthComponent, out var health)
           && GodotObject.IsInstanceValid(health) && health!.IsDead;

    private bool MatchesCategory(ICombatant candidate)
    {
        if (candidate.OwnerNode is not IIdentifiable identifiable) { return false; }
        var identity = identifiable.GetIdentity();
        if (identity?.Categories == null) { return false; }
        foreach (var cat in identity.Categories)
        {
            if (cat == null) { continue; }
            foreach (var target in TargetCategories)
            {
                if (target != null && cat.IsOrDescendsFrom(target)) { return true; }
            }
        }
        return false;
    }

    private bool HasAnyExcludedTag(ICombatant candidate)
    {
        // Look up candidate's StatusEffectComponent via blackboard. If absent, candidate
        // cannot have any status tags by definition — they are NOT excluded.
        if (candidate.Blackboard == null) { return false; }
        if (!candidate.Blackboard.TryGet<StatusEffectComponent>(Implementation.AI.BB.BBDataSig.StatusEffects, out var sec)
            || sec == null)
        {
            return false;
        }

        foreach (var tag in ExcludeIfPresent)
        {
            if (tag != null && sec.HasTag(tag)) { return true; }
        }
        return false;
    }

#if TOOLS
    /// <summary>
    /// Test helper — sets private export fields without needing .tres files.
    /// </summary>
    internal void SetTestValues(
        float chancePerEvaluation,
        int maxGenerations,
        int maxTargetsPerEvaluation = 1,
        Curve? falloff = null,
        Category? targetCategory = null,
        GCol.Array<CombatTag>? excludeIfPresent = null,
        float range = 2.5f,
        float evaluationInterval = 1.0f,
        int maxEvaluations = -1)
    {
        ChancePerEvaluation = chancePerEvaluation;
        MaxGenerations = maxGenerations;
        MaxTargetsPerEvaluation = maxTargetsPerEvaluation;
        ChanceFalloffByGeneration = falloff;
        TargetCategories = new GCol.Array<Category>();
        if (targetCategory != null) { TargetCategories.Add(targetCategory); }
        if (excludeIfPresent != null) { ExcludeIfPresent = excludeIfPresent; }
        Range = range;
        EvaluationInterval = evaluationInterval;
        MaxEvaluations = maxEvaluations;
    }
#endif
}
