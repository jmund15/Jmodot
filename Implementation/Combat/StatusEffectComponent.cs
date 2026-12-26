using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Reactions;
using Jmodot.Core.Combat.Status;
using Jmodot.Core.Components;
using Jmodot.Core.Pooling;
using Jmodot.Core.AI.BB;
using Jmodot.Core.AI.Perception;
using Jmodot.Core.Health;
using Jmodot.Core.Identification;
using Jmodot.Implementation.Combat.Status;
using Jmodot.Implementation.Health;
using GCol = Godot.Collections;

namespace Jmodot.Implementation.Combat;

using AI.BB;
using Shared;
using Jmodot.Implementation.Physics;

/// <summary>
/// Manages active status effects (Runners) on an entity.
/// Acts as a container for StatusRunner nodes and a registry for active Tags.
/// </summary>
[GlobalClass] // TODO: ideally should be a 'Tool'
public partial class StatusEffectComponent : Node, IComponent, IBlackboardProvider, IPoolResetable
{
    #region IBlackboardProvider Implementation
    /// <summary>
    /// Auto-registers this component under <see cref="BBDataSig.StatusEffects"/> during
    /// EntityNodeComponentsInitializer Phase 0, so every init path (stat-full and stat-less)
    /// exposes it to blackboard-resolving effects (TickEffect / FreezeEffect / Duration / Delay).
    /// Mirrors <see cref="CombatantComponent.Provision"/>.
    /// </summary>
    public (StringName Key, object Value)? Provision => (BBDataSig.StatusEffects, this);
    #endregion

    #region Events
    public event Action<StatusRunner> StatusAdded = delegate { };
    public event Action<StatusRunner, bool> StatusRemoved = delegate { };

    /// <summary>
    /// Fired when a specific tag count goes from 0 to 1.
    /// </summary>
    public event Action<CombatTag> TagStarted = delegate { };

    /// <summary>
    /// Fired when a specific tag count goes from 1 to 0.
    /// </summary>
    public event Action<CombatTag> TagEnded = delegate { };
    #endregion

    #region Configuration

    /// <summary>
    /// Optional registry of category interactions (e.g., Water cancels Fire).
    /// If null, no category interactions are processed.
    /// </summary>
    [Export] public CategoryInteractionRegistry? InteractionRegistry { get; set; }

    /// <summary>
    /// Categories this entity is immune to. An incoming runner whose tags are-or-descend-from any
    /// of these is rejected at acceptance (before stack policies). Empty = accept everything.
    /// </summary>
    [Export] public GCol.Array<Category> ImmuneCategories { get; set; } = new();

    #endregion

    #region Private State
    private readonly Dictionary<CombatTag, int> _activeTags = new();
    private readonly List<StatusRunner> _activeRunners = new();
    private IBlackboard _blackboard = null!;

    /// <summary>
    /// Count of active runners carrying a non-null SpreadConfig. Used to gate
    /// per-physics-tick spread driving so non-spreading entities pay zero per-tick
    /// cost (most NPCs / non-burning entities). Toggled on AddStatus / HandleStatusFinished.
    /// </summary>
    private int _spreadableRunnerCount;
    private readonly HashSet<(CategoryInteraction Row, Type RunnerType)> _warnedHoldRows = new();
    #endregion

    #region IComponent Implementation
    public bool IsInitialized { get; private set; }

    public bool Initialize(IBlackboard bb)
    {
        _blackboard = bb;
        IsInitialized = true;
        // Default-off: re-enabled by AddStatus when a runner with SpreadConfig joins.
        SetPhysicsProcess(false);
        Initialized();
        return true;
    }

    private HealthComponent? _health;

    public void OnPostInitialize()
    {
        // A pooled body clears its health subscribers on reset, so this runs again on the next life.
        if (!_blackboard.TryGet<HealthComponent>(BBDataSig.HealthComponent, out _health) || _health == null) { return; }
        _health.OnDied -= OnBodyDied;
        _health.OnDied += OnBodyDied;
    }

    private void OnBodyDied(HealthChangeEventArgs _) => ClearAll();

    /// <summary>
    /// Production driver for spread cadence. Replaces the previous component-level Timer:
    /// each runner's <see cref="StatusRunner.SpreadEvalAccumulator"/> advances by delta, and
    /// when it crosses its config's <see cref="StatusSpreadConfig.EvaluationInterval"/> a
    /// single evaluation fires (overshoot preserved). Skipped while uninitialized so unit
    /// tests that construct the component bare aren't accidentally driven.
    /// </summary>
    public override void _PhysicsProcess(double delta)
    {
        if (!IsInitialized) { return; }
        TickSpread(delta);
    }
    public event Action Initialized = delegate { };

    public Node GetUnderlyingNode() => this;
    #endregion

    #region Public API

    /// <summary>
    /// Attempts to add a status runner, respecting stack policies and category interactions.
    /// </summary>
    /// <param name="runner">The status runner to add.</param>
    /// <param name="combatant">The target combatant.</param>
    /// <param name="context">The hit context.</param>
    /// <returns>
    /// True only when <paramref name="runner"/> is an active child of this component on return (a replace-oldest
    /// policy still adopts it). False when it is not: rejected, merged into an existing runner by a refresh-oldest
    /// policy, or ended inside its own start. The caller must free a runner this returns false for.
    /// </returns>
    public bool AddStatus(StatusRunner runner, ICombatant combatant, HitContext context)
    {
        // A dead or broken body holds no status, whatever is left of it in the scene.
        if (!IsInitialized || (IsInstanceValid(_health) && _health!.IsDead))
        {
            return false;
        }

        // Immunity gate (before stack policies): reject a runner whose any tag is-or-descends-from
        // any immune category. Generic — the consuming game wires the categories
        // (e.g. an invulnerability window, or a phased/intangible state).
        if (ImmuneCategories is { Count: > 0 } immune && runner.Tags.Any(t => t != null &&
            immune.Any(c => c != null && t.IsOrDescendsFrom(c))))
        {
            JmoLogger.Info(this, $"[Status] Rejected by immunity: {string.Join(", ", runner.Tags.Select(t => t?.CategoryName ?? "null"))}");
            return false;
        }

        // Step 1: Evaluate stack policies for all tags on the incoming runner
        var policyResult = EvaluateStackPolicies(runner.Tags);

        if (!policyResult.IsAccepted && !policyResult.ShouldRefreshOldest)
        {
            // Fully rejected - don't add
            JmoLogger.Debug(this, $"[Status] Rejected by stack policy: {string.Join(", ", runner.Tags.Select(t => t?.CategoryName ?? "null"))}");
            return false;
        }

        if (policyResult.ShouldRefreshOldest)
        {
            // Renew the oldest runner with a matching tag; the incoming runner is never adopted.
            RefreshOldestMatchingRunner(runner);
            return false;
        }

        if (policyResult.ShouldReplaceOldest)
        {
            // Remove the oldest runner with a matching tag before adding new one
            RemoveOldestMatchingRunner(runner.Tags);
        }

        // Step 2: Process category interactions (e.g., Water cancels Fire)
        if (!ProcessCategoryInteractions(runner))
        {
            JmoLogger.Info(this, $"[Status] Rejected by category interaction: {string.Join(", ", runner.Tags.Select(t => t?.CategoryName ?? "null"))}");
            return false;
        }

        // Step 3: Add the runner
        AddChild(runner);
        _activeRunners.Add(runner);

        // Subscribed and counted before the tags are announced and before Start: a tag listener may end
        // this runner, and a runner may end itself inside Start (self-terminating durations). Either
        // fires HandleStatusFinished, which must find the runner fully booked.
        runner.OnStatusFinished += HandleStatusFinished;
        if (runner.SpreadConfig != null)
        {
            _spreadableRunnerCount++;
            SetPhysicsProcess(true);
        }

        RegisterTags(runner.Tags);
        if (!_activeRunners.Contains(runner))
        {
            return false;
        }

        runner.Start(combatant, context);
        RefreshHolds();

        // A runner that ended inside Start was already announced as removed and is queued for deletion.
        if (!_activeRunners.Contains(runner))
        {
            return false;
        }

        StatusAdded?.Invoke(runner);
        return true;
    }

    public bool HasTag(CombatTag tag)
    {
        return _activeTags.TryGetValue(tag, out int count) && count > 0;
    }

    /// <summary>
    /// Snapshot of all currently-active <see cref="CombatTag"/>s on this entity. Materialized
    /// each call so consumers (e.g., reaction resolvers) get a stable read; cheap for typical
    /// counts (a few active statuses at a time).
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<CombatTag> GetActiveTags()
    {
        if (_activeTags.Count == 0)
        {
            return System.Array.Empty<CombatTag>();
        }
        var list = new List<CombatTag>(_activeTags.Count);
        foreach (var kvp in _activeTags)
        {
            if (kvp.Value > 0) { list.Add(kvp.Key); }
        }
        return list;
    }

    /// <summary>
    /// Gets the count of active instances with the specified tag.
    /// </summary>
    public int GetTagCount(CombatTag tag)
    {
        return _activeTags.TryGetValue(tag, out int count) ? count : 0;
    }

    /// <summary>
    /// Gets all active runners with the specified tag.
    /// </summary>
    public IEnumerable<StatusRunner> GetRunnersWithTag(CombatTag tag)
    {
        return _activeRunners.Where(r => r.Tags.Contains(tag));
    }

    /// <summary>
    /// Gets all active runners whose tags match or descend from the specified category.
    /// Uses hierarchical matching — a query for "Fire" matches tags like "Burn" if Burn descends from Fire.
    /// </summary>
    public IEnumerable<StatusRunner> GetRunnersWithCategory(Category category)
    {
        return _activeRunners.Where(r =>
            r.Tags.Any(t => t?.IsOrDescendsFrom(category) == true));
    }

    /// <summary>
    /// Immediately stops and removes all active status effects.
    /// Used for full entity reset (e.g., session restart).
    /// </summary>
    public void ClearAll()
    {
        var runners = _activeRunners.ToList();

        foreach (var runner in runners)
        {
            runner.Stop(wasDispelled: true);
        }

        if (runners.Count > 0) { JmoLogger.Info(this, $"[Status] Cleared {runners.Count} effects."); }
    }

    public void OnPoolReset() => ClearAll();
    #endregion

    #region Stack Policy Evaluation

    /// <summary>
    /// Evaluates stack policies for all tags and returns the most restrictive result.
    /// </summary>
    private StackPolicyResult EvaluateStackPolicies(IEnumerable<CombatTag> tags)
    {
        var result = StackPolicyResult.Accept();

        foreach (var tag in tags)
        {
            if (tag?.StackPolicy == null)
            {
                continue;
            }

            var currentCount = GetTagCount(tag);
            var tagResult = tag.StackPolicy.Evaluate(currentCount);

            // Most restrictive wins:
            // Reject > RefreshOldest > ReplaceOldest > Accept
            if (!tagResult.IsAccepted && !tagResult.ShouldRefreshOldest && !tagResult.ShouldReplaceOldest)
            {
                // Full reject - return immediately
                return tagResult;
            }

            if (tagResult.ShouldRefreshOldest && !result.ShouldRefreshOldest)
            {
                result = tagResult;
            }
            else if (tagResult.ShouldReplaceOldest && !result.ShouldRefreshOldest && !result.ShouldReplaceOldest)
            {
                result = tagResult;
            }
        }

        return result;
    }

    private void RefreshOldestMatchingRunner(StatusRunner incomingRunner)
    {
        foreach (var tag in incomingRunner.Tags)
        {
            if (tag == null)
            {
                continue;
            }

            var oldest = GetOldestRunnerWithTag(tag);
            if (oldest is IDurationRefreshable refreshable)
            {
                var timed = oldest as IDurationModifiable;
                float remaining = timed?.RemainingDuration ?? 0f;
                bool took = refreshable.RefreshDuration(incomingRunner);
                // The runner has taken the incoming duration; Extend and Max fold the old time back in.
                // An endless status has no remaining time to fold in, and an ignored dose adds none.
                if (took && timed != null && remaining > 0f && tag.StackPolicy?.DurationBehavior is DurationStackBehavior.Extend or DurationStackBehavior.Max)
                {
                    timed.SetDuration(tag.StackPolicy.CalculateDuration(remaining, timed.RemainingDuration));
                }
                JmoLogger.Debug(this, $"[Status] Refreshed duration for {tag.CategoryName}");
                return;
            }
        }
    }

    private void RemoveOldestMatchingRunner(IEnumerable<CombatTag> tags)
    {
        foreach (var tag in tags)
        {
            if (tag == null)
            {
                continue;
            }

            var oldest = GetOldestRunnerWithTag(tag);
            if (oldest != null)
            {
                oldest.Stop(wasDispelled: true);
                JmoLogger.Debug(this, $"[Status] Replaced oldest {tag.CategoryName} runner");
                return;
            }
        }
    }

    private StatusRunner? GetOldestRunnerWithTag(CombatTag tag)
    {
        // First runner added is oldest (list maintains insertion order)
        return _activeRunners.FirstOrDefault(r => r.Tags.Contains(tag));
    }

    #endregion

    #region Category Interaction Processing

    /// <summary>
    /// Per-entity export wins; falls back to the project-wide seam (wired from the consuming game's autoload).
    /// </summary>
    private CategoryInteractionRegistry? ActiveInteractionRegistry => InteractionRegistry ?? StatusDefaults.InteractionRegistry;

    /// <summary>
    /// Sets each holdable status held while another active status holds it under a HoldWhileActive row.
    /// Warns once per (row, runner type) when a hold row names a status that cannot be held.
    /// </summary>
    private void RefreshHolds()
    {
        var registry = ActiveInteractionRegistry;
        if (registry == null)
        {
            return;
        }

        foreach (var runner in _activeRunners)
        {
            if (runner is not IHoldable holdable)
            {
                WarnUnholdableHoldRows(runner, registry);
                continue;
            }

            bool held = _activeRunners.Any(other => other != runner && runner.Tags.Any(mine =>
                other.Tags.Any(theirs => registry.IsHeldBy(mine, theirs))));
            if (holdable.IsHeld != held)
            {
                holdable.SetHeld(held);
            }
        }
    }

    private void WarnUnholdableHoldRows(StatusRunner runner, CategoryInteractionRegistry registry)
    {
        foreach (var row in registry.Interactions)
        {
            if (row.Effect != CategoryInteractionEffect.HoldWhileActive)
            {
                continue;
            }

            bool matches = runner.Tags.Any(mine => _activeRunners.Any(other => other != runner &&
                other.Tags.Any(theirs => row.Matches(mine, theirs))));
            if (matches && _warnedHoldRows.Add((row, runner.GetType())))
            {
                JmoLogger.Warning(this, $"[Status] HoldWhileActive row {row.IncomingCategory?.CategoryName} while {row.ExistingCategory?.CategoryName} " +
                    $"matched {runner.GetType().Name}, which cannot be held; the row does nothing for it.");
            }
        }
    }

    /// <summary>
    /// Processes category interactions for an incoming runner.
    /// Returns false if the incoming runner should be rejected (CancelIncoming/CancelBoth).
    /// CombatTag IS a Category now, so we query the registry with the tags directly.
    /// </summary>
    private bool ProcessCategoryInteractions(StatusRunner incomingRunner)
    {
        var registry = ActiveInteractionRegistry;
        if (registry == null)
        {
            return true;
        }

        var incomingTags = incomingRunner.Tags
            .Where(t => t != null)
            .ToList();

        if (incomingTags.Count == 0)
        {
            return true;
        }

        bool rejectIncoming = false;

        foreach (var incomingTag in incomingTags)
        {
            var runnersToProcess = _activeRunners.ToList();

            foreach (var activeRunner in runnersToProcess)
            {
                foreach (var activeTag in activeRunner.Tags)
                {
                    if (activeTag == null)
                    {
                        continue;
                    }

                    var interaction = registry.GetInteraction(incomingTag, activeTag);
                    if (interaction == null)
                    {
                        continue;
                    }

                    ApplyInteractionEffect(interaction, activeRunner, incomingRunner, ref rejectIncoming);
                }
            }
        }

        return !rejectIncoming;
    }

    private void ApplyInteractionEffect(CategoryInteraction interaction, StatusRunner existingRunner, StatusRunner incomingRunner, ref bool rejectIncoming)
    {
        switch (interaction.Effect)
        {
            case CategoryInteractionEffect.CancelExisting:
                existingRunner.Stop(wasDispelled: true);
                JmoLogger.Info(this, "[Status] Interaction canceled existing effect");
                break;

            case CategoryInteractionEffect.ReduceDuration:
                if (existingRunner is IDurationModifiable modifiable)
                {
                    modifiable.ReduceDuration(interaction.Magnitude);
                    JmoLogger.Debug(this, $"[Status] Interaction reduced duration by {interaction.Magnitude}");
                }
                break;

            case CategoryInteractionEffect.CancelBoth:
                existingRunner.Stop(wasDispelled: true);
                rejectIncoming = true;
                JmoLogger.Info(this, "[Status] Interaction canceled both incoming and existing effects");
                break;

            case CategoryInteractionEffect.Amplify:
                if (existingRunner is IAmplifiable amplifiable)
                {
                    amplifiable.Amplify(interaction.Magnitude);
                    JmoLogger.Debug(this, $"[Status] Interaction amplified effect by {interaction.Magnitude}");
                }
                break;

            case CategoryInteractionEffect.CancelIncoming:
                rejectIncoming = true;
                JmoLogger.Info(this, "[Status] Interaction canceled incoming effect");
                break;

            case CategoryInteractionEffect.Transform:
                JmoLogger.Warning(this, "Transform interaction not yet implemented");
                break;

            // Held state is set by RefreshHolds, not on arrival.
            case CategoryInteractionEffect.HoldWhileActive:
                break;
        }
    }

    #endregion

    #region Internal Logic
    private void HandleStatusFinished(StatusRunner runner, bool wasDispelled)
    {
        // Unsubscribe to prevent memory leaks
        runner.OnStatusFinished -= HandleStatusFinished;

        // Remove from active runners list
        _activeRunners.Remove(runner);

        if (runner.SpreadConfig != null && _spreadableRunnerCount > 0)
        {
            _spreadableRunnerCount--;
            if (_spreadableRunnerCount == 0) { SetPhysicsProcess(false); }
        }

        UnregisterTags(runner.Tags);
        RefreshHolds();

        // This will notify the combatant
        StatusRemoved?.Invoke(runner, wasDispelled);

        // Note: runner.QueueFree() is called inside runner.Stop()
    }
    private void RegisterTags(IEnumerable<CombatTag> tags)
    {
        // Every tag is counted before any is announced, so a listener that ends the status releases
        // exactly what it holds.
        var started = new List<CombatTag>();
        foreach (var tag in tags)
        {
            if (tag == null) { continue; }

            if (!_activeTags.ContainsKey(tag))
            {
                _activeTags[tag] = 0;
            }

            _activeTags[tag]++;

            if (_activeTags[tag] == 1)
            {
                started.Add(tag);
            }
        }

        foreach (var tag in started)
        {
            if (_activeTags.ContainsKey(tag))
            {
                TagStarted?.Invoke(tag);
            }
        }
    }

    private void UnregisterTags(IEnumerable<CombatTag> tags)
    {
        foreach (var tag in tags)
        {
            if (tag == null) { continue; }

            if (_activeTags.ContainsKey(tag))
            {
                _activeTags[tag]--;

                if (_activeTags[tag] <= 0)
                {
                    _activeTags.Remove(tag);
                    TagEnded?.Invoke(tag);
                }
            }
        }
    }
    #endregion

    #region Spread Evaluation

    private const int MaxSpreadQueryHits = 512;

    /// <summary>
    /// Walks every active runner with a SpreadConfig and runs a single evaluation on each
    /// (regardless of cadence — for one-shot orchestration tests + non-time-driven contexts).
    /// Honors <see cref="StatusSpreadConfig.CanEvaluate"/> so the per-runner cap is enforced
    /// uniformly with the cadence-driven path.
    /// </summary>
    public void EvaluateSpread()
    {
        if (!IsInitialized) { return; }

        // ToList: SpawnSpreadRunner mutates _activeRunners (via AddStatus); iterating a snapshot
        // avoids "collection was modified" exceptions and double-evaluation of fresh siblings
        // within the same tick (their first evaluation happens on the next tick).
        foreach (var runner in _activeRunners.ToList())
        {
            EvaluateSpreadForRunner(runner);
        }
    }

    /// <summary>
    /// Cadence + cap driver. Advances each runner's accumulator by <paramref name="delta"/>
    /// and fires evaluations when the configured interval is crossed, until either the
    /// accumulator dips back below the interval or the per-runner cap is reached. Public so
    /// tests can drive deterministic time without a SceneTree.
    /// </summary>
    public void TickSpread(double delta)
    {
        if (!IsInitialized) { return; }
        if (delta <= 0) { return; }
        // Per-tick perf is gated upstream by SetPhysicsProcess(false) when no runner has a
        // SpreadConfig (toggled by AddStatus / HandleStatusFinished). This public API
        // remains directly invokable from tests that bypass AddStatus and inject runners
        // through other paths — the foreach below filters per-runner via cfg==null.

        float dt = (float)delta;
        foreach (var runner in _activeRunners.ToList())
        {
            var cfg = runner.SpreadConfig;
            if (cfg == null) { continue; }
            if (runner is IHoldable { IsHeld: true }) { continue; }
            // Defensive: an interval of 0 or negative would make the drain loop never decrement
            // and spin forever (or until MaxEvaluations clamps it). PropertyHint clamps in the
            // editor, but SetTestValues / programmatic Resource construction can bypass that.
            if (cfg.EvaluationInterval <= 0f) { continue; }

            runner.SpreadEvalAccumulator += dt;

            // Interval may be sampled multiple times per call when delta exceeds it (slow
            // frames, manual large ticks). Loop until we either drain below interval or hit cap.
            while (runner.SpreadEvalAccumulator >= cfg.EvaluationInterval
                   && cfg.CanEvaluate(runner.SpreadEvaluationCount))
            {
                runner.SpreadEvalAccumulator -= cfg.EvaluationInterval;
                EvaluateSpreadForRunner(runner);
            }

            // Cap exhausted with leftover accumulator: clamp to 0 so we don't keep growing it.
            if (!cfg.CanEvaluate(runner.SpreadEvaluationCount))
            {
                runner.SpreadEvalAccumulator = 0f;
            }
        }
    }

    /// <summary>
    /// One evaluation pass for a single runner. Honors generation gate (via TryEvaluate),
    /// chance, filtering, AND <see cref="StatusSpreadConfig.CanEvaluate"/>. Increments
    /// <see cref="StatusRunner.SpreadEvaluationCount"/> when an evaluation actually runs
    /// (regardless of whether it picks any target — the cap counts attempts, not successes).
    /// </summary>
    private void EvaluateSpreadForRunner(StatusRunner runner)
    {
        var cfg = runner.SpreadConfig;
        if (cfg == null) { return; }
        if (runner.Target == null) { return; }
        if (!cfg.CanEvaluate(runner.SpreadEvaluationCount)) { return; }

        runner.SpreadEvaluationCount++;

        var nearby = QueryNearbyTargets(runner.Target, cfg.Range, cfg.SpreadCollisionMask);
        if (!cfg.TryEvaluate(runner, nearby, out var picks)) { return; }

        int newGen = runner.SpreadGeneration + 1;
        for (int pickIdx = 0; pickIdx < picks.Count; pickIdx++)
        {
            // Checked for the picks alone, one ray per jump that would happen: a blocked pick is a lost jump.
            if (!HasClearSightline(runner.Target, picks[pickIdx])) { continue; }
            SpawnSpreadRunner(runner, picks[pickIdx], newGen, pickIdx);
        }
    }

    /// <summary>
    /// A status jumps only along a clear line, by the rule line-of-sight sensors use: the project's sight
    /// occluders block it, eye to eye. A creature never does, and neither end's own body counts, so a wall can catch.
    /// Always clear when the project wires no occlusion mask.
    /// </summary>
    private static bool HasClearSightline(ICombatant from, ICombatant to)
    {
        if (PerceptionDefaults.SightOcclusionMask3D is not { } mask) { return true; }
        if (from.OwnerNode is not Node3D source || to.OwnerNode is not Node3D target) { return true; }
        if (!source.IsInsideTree() || source.GetWorld3D()?.DirectSpaceState is not { } space) { return true; }

        var offset = Vector3.Up * PerceptionDefaults.SightHeight3D;
        var exclude = new GCol.Array<Rid>();
        if (source is CollisionObject3D sourceBody) { exclude.Add(sourceBody.GetRid()); }
        if (target is CollisionObject3D targetBody) { exclude.Add(targetBody.GetRid()); }
        var query = PhysicsRayQueryParameters3D.Create(
            source.GlobalPosition + offset, target.GlobalPosition + offset, mask, exclude);
        using var hit = SceneryRay.Cast(space, query, exclude);
        return hit.Count == 0;
    }

    /// <summary>
    /// Returns each ICombatant in <paramref name="radius"/> world-units around the host target's
    /// position once: a body that is or contains one at any depth, or a hurtbox (for entities with no
    /// body). An entity whose hurtbox cannot currently be hit is skipped, and other areas (sensors, hitboxes, zones)
    /// reach nothing.
    /// Virtual so tests can override with deterministic candidate sets without driving real physics queries.
    /// </summary>
    protected virtual IEnumerable<ICombatant> QueryNearbyTargets(ICombatant host, float radius, uint collisionMask = uint.MaxValue)
    {
        var result = new List<ICombatant>();
        if (host.OwnerNode is not Node3D origin) { return result; }
        if (!origin.IsInsideTree()) { return result; }

        var space = origin.GetWorld3D()?.DirectSpaceState;
        if (space == null) { return result; }

        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = new SphereShape3D { Radius = radius },
            Transform = new Transform3D(Basis.Identity, origin.GlobalPosition),
            CollisionMask = collisionMask,
            CollideWithAreas = true
        };

        // The engine's default of 32 results would let floor tiles and sensor areas crowd out combatants.
        var hits = space.IntersectShape(query, MaxSpreadQueryHits);
        foreach (var hit in hits)
        {
            var collider = hit["collider"].As<Node3D>();
            if (collider == null || !IsInstanceValid(collider)) { continue; }
            if (collider == origin) { continue; }

            ICombatant? combatant = null;
            if (collider is HurtboxComponent3D hurtbox)
            {
                if (hurtbox.CanReceiveHit()) { combatant = hurtbox.Combatant; }
            }
            else if (collider is not Area3D)
            {
                // ICombatant may be the body itself or sit anywhere under it. The search is breadth-first, so
                // the body's own combatant wins over one belonging to something attached to it.
                combatant = collider as ICombatant;
                if (combatant == null) { collider.TryGetFirstChildOfInterface(out combatant); }
                // The body cannot say whether the entity can be hit right now (a dodge roll, a knockdown); its hurtbox can.
                if (combatant?.Blackboard is { } bb
                    && bb.TryGet<HurtboxComponent3D>(BBDataSig.HurtboxComponent, out var ownHurtbox)
                    && ownHurtbox?.CanReceiveHit() == false) { combatant = null; }
            }

            // An entity is hit once per shape, by its body and by its hurtbox.
            if (combatant != null && combatant != host && !result.Contains(combatant)) { result.Add(combatant); }
        }

        return result;
    }

    /// <summary>
    /// Re-Apply the source runner's <see cref="StatusRunner.SourceEffect"/> on the picked
    /// target with an incremented spread generation. SourceEffect is shared across all
    /// descendants of the original cast — save/restore SpreadGeneration around Apply so
    /// stale generation values don't leak to subsequent reads (telemetry, debug log,
    /// later iterations of the foreach in EvaluateSpread).
    /// </summary>
    private void SpawnSpreadRunner(StatusRunner sourceRunner, ICombatant pickedTarget, int newGeneration, int pickIdx)
    {
        if (sourceRunner.SourceEffect is not ISpreadAwareCombatEffect spreadAware)
        {
            // Runner was created outside the spread-aware factory path — can't reproduce.
            return;
        }

        int previousGeneration = spreadAware.SpreadGeneration;
        int? previousStreamSeed = spreadAware.NextStreamSeed;
        spreadAware.SpreadGeneration = newGeneration;
        // Each spawned child gets its own deterministic stream seed via the generation chain, so its
        // future spread rolls are reproducible and disjoint from its parent's and its siblings'.
        // Keyed SeedKinds.Spread (NOT StatusSpread): the child derivation hangs off the parent's StreamSeed,
        // which is also the root of the parent's StatusSpread-keyed roll draws — a distinct key keeps these
        // child stream seeds from colliding with those rolls.
        spreadAware.NextStreamSeed = sourceRunner.StreamSeed.HasValue
            ? Shared.SeedManager.DeriveChild(sourceRunner.StreamSeed.Value, Shared.SeedKinds.Spread, newGeneration, pickIdx)
            : (int?)null;
        try
        {
            spreadAware.Apply(pickedTarget, sourceRunner.Context);
        }
        finally
        {
            spreadAware.SpreadGeneration = previousGeneration;
            spreadAware.NextStreamSeed = previousStreamSeed;
        }
    }

    #endregion

    #region Test Helpers
#if TOOLS
    /// <summary>
    /// Test-only: directly register tags as active without instantiating a full StatusRunner.
    /// Lets transition-condition tests assert tag-presence semantics in isolation.
    /// </summary>
    internal void _TestRegisterTags(IEnumerable<CombatTag> tags) => RegisterTags(tags);

    /// <summary>
    /// Test-only: directly unregister tags. Pairs with _TestRegisterTags for symmetric setup/teardown.
    /// </summary>
    internal void _TestUnregisterTags(IEnumerable<CombatTag> tags) => UnregisterTags(tags);

    /// <summary>
    /// Test-only: inject a StatusRunner into the active list, bypassing AddStatus' policy /
    /// category-interaction / tag-registration pipeline. Used by spread-orchestration tests that
    /// need a runner present without exercising the acceptance path.
    /// </summary>
    internal void _TestAddRunner(StatusRunner runner) => _activeRunners.Add(runner);
#endif
    #endregion
}
