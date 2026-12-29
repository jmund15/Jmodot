using System;
using System.Collections.Generic;
using Jmodot.Core.Combat;
using Jmodot.Core.Components;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Math;
using Jmodot.Core.Pooling;
using Jmodot.Core.Stats;
using GCol = Godot.Collections;
using Godot;

namespace Jmodot.Implementation.Combat;

using AI.BB;
using Shared;

/// <summary>
/// 2D twin of <see cref="HitboxComponent3D"/>. A generic collision sensor that
/// delivers attack payloads to Hurtboxes.
///
/// Responsibilities:
/// - Detect Overlaps (AreaEntered).
/// - Debounce (Prevent multi-hits on the same frame/attack cycle).
/// - Deliver Payload (Call Hurtbox.ProcessHit).
///
/// Modes:
/// - Standard: Hits target once per StartAttack().
/// - Continuous: Hits targets repeatedly based on TickInterval.
///
/// Registers on the shared BBDataSig.HitboxComponent key.
/// </summary>
[GlobalClass, Tool]
public partial class HitboxComponent2D : Area2D, IComponent, IBlackboardProvider, IPoolResetable
{
    #region IBlackboardProvider Implementation
    /// <summary>
    /// Suppressed when <see cref="RegisterOnBlackboard"/> is false so an entity can carry a SECOND
    /// hitbox referenced by explicit node reference without clobbering the primary hitbox on the
    /// shared <see cref="BBDataSig.HitboxComponent"/> key.
    /// </summary>
    public (StringName Key, object Value)? Provision
        => RegisterOnBlackboard ? (BBDataSig.HitboxComponent, this) : null;
    #endregion

    #region Events
    public event Action<HurtboxComponent2D, IAttackPayload> OnHitRegistered = delegate { };
    public event Action OnAttackStarted = delegate { };
    public event Action OnAttackFinished = delegate { };

    /// <summary>
    /// Fired as an attack window closes, carrying how many distinct hurtboxes it reached,
    /// one that refused the hit included, unless this hitbox hits again on its own. Zero means this hitbox reached nothing — the signal a miss/whiff response hangs on.
    /// <para>
    /// This reports what the HITBOX observed, not whether the attack connected: those differ
    /// whenever a consumer damages through another path, so owning the "did it connect" predicate
    /// is the consumer's job and this event supplies the fact it reasons from.
    /// </para>
    /// <para>
    /// Fires after <see cref="Deactivate"/> and before <see cref="OnAttackFinished"/>, once per
    /// <see cref="EndAttack"/> that had an active window. Cleared by <see cref="OnPoolReset"/> like
    /// every other event here, so a pooled hitbox's subscribers must be re-attached per use.
    /// </para>
    /// </summary>
    public event Action<int> OnAttackResolved = delegate { };
    #endregion

    #region Configuration
    /// <summary>On: hits everything inside again and again, such as a flame. Off: hits each target once per attack.</summary>
    [ExportGroup("Hit Behavior")]
    [Export] public bool IsContinuous { get; set; } = false;
    /// <summary>Seconds between repeat hits while continuous. Smaller hurts more often.</summary>
    [Export] public float ContinuousTickInterval { get; set; } = 0.1f;
    /// <summary>What a hit does when the attack is started without effects of its own.</summary>
    [Export] public GCol.Array<CombatEffectFactory> DefaultEffects { get; set; } = new();
    /// <summary>On: starts attacking with the default effects as soon as it enters the scene.</summary>
    [Export] public bool AutoStartWithDefault { get; set; } = false;

    /// <summary>
    /// When true (default), this hitbox registers on the shared <see cref="BBDataSig.HitboxComponent"/>
    /// key. Set false for a secondary hitbox reached by explicit node reference (mirrors 3D).
    /// </summary>
    [Export] public bool RegisterOnBlackboard { get; set; } = true;
    #endregion

    #region Public State
    public bool IsActive { get; private set; }
    public IAttackPayload? CurrentPayload { get; private set; }

    /// <summary>
    /// Optional pre-hit hook that filters/modifies the payload before ProcessHit.
    /// Set by game-layer components (e.g., reaction systems) to intercept combat payloads.
    /// Cleared on pool reset for clean reuse. The original payload is always preserved
    /// for OnHitRegistered subscribers regardless of what the interceptor returns.
    /// </summary>
    public IPayloadInterceptor2D? PayloadInterceptor { get; set; }

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.FactorySource"/>. Optional runtime-wired source of
    /// ADDITIONAL effect factories for each swing, appended after <see cref="DefaultEffects"/> under
    /// this hitbox's single effect-index cursor. Null = today's behavior exactly. Queried once per
    /// <see cref="StartDefaultAttack"/>; cleared on pool reset, so a game-layer owner must re-install
    /// it on pool acquire.
    /// <para>
    /// <b>Ordering contract.</b> An <see cref="AutoStartWithDefault"/> hitbox assembles its swing
    /// as soon as it is both ready and initialized, so the source must be installed BEFORE then.
    /// </para>
    /// </summary>
    public IEffectFactorySource? FactorySource { get; set; }
    #endregion

    #region Private State
    private HurtboxComponent2D? _selfHurtbox = null;
    // NOT readonly: UseSharedHitRegistry swaps in a group-shared set for cross-hitbox dedup.
    // _ownsHitLedger is false while that set is on loan: the set's lifetime is the injector's,
    // so start/end of an attack must not empty someone else's record.
    private HashSet<HurtboxComponent2D> _hitHurtboxes = new();
    // Targets that refused this attack's hit. An overlap is announced once, so nothing else offers it to them again.
    private readonly List<HurtboxComponent2D> _refusedBy = new();
    private bool _endPending;
    private bool _ownsHitLedger = true;
    // NOT readonly: IntervalClock is a mutable struct.
    private IntervalClock _tickClock = new();

    /// <summary>
    /// Number of physics frames to retry the pending overlap check.
    /// Mirrors the 3D broadphase-sync workaround: GetOverlappingAreas() needs
    /// physics to update AFTER Monitoring=true, which can take 2-3 frames when
    /// spawned during physics callbacks.
    /// </summary>
    private const int PendingOverlapRetryFrames = 3;

    private int _pendingOverlapRetries = 0;

    // Cached Blackboard REFERENCE (not the seed value); _attackSeq is the per-entity attack counter,
    // lazily built from the live EntitySeed and nulled on pool reset. Mirrors HitboxComponent3D.
    private IBlackboard? _bb;
    private Shared.SeedSequence? _attackSeq;

    // Each fold violation is an authoring mistake, not a per-swing event: latch on the offending
    // source instance so a continuous attack logs once, and a re-installed source can re-report.
    private IEffectFactorySource? _noFoldTargetLatch;
    private IEffectFactorySource? _unmarkedSlotDamageLatch;
    #endregion

    #region IComponent Implementation
    public bool IsInitialized { get; private set; }

    public bool Initialize(IBlackboard bb)
    {
        _bb = bb;
        bb?.TryGet(BBDataSig.HurtboxComponent, out _selfHurtbox);

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        if (AutoStartWithDefault && IsNodeReady() && CurrentPayload == null)
        {
            StartDefaultAttack();
        }
    }

    public event Action Initialized = delegate { };

    public Node GetUnderlyingNode() => this;
    #endregion

    #region Godot Lifecycle
    public override void _Ready()
    {
        // Deactivate would write Monitoring into the scene being edited.
        if (Engine.IsEditorHint()) { return; }

        AreaEntered += OnAreaEntered;

        // Start cold. Deferred deactivation because _Ready CAN run inside physics callbacks
        // when AddChild is called during OnAreaEntered signal chains.
        Deactivate();

        if (AutoStartWithDefault && IsInitialized)
        {
            StartDefaultAttack();
        }
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = ConfigWarnings.SetupFaults(this);

        // A scripted parent may initialize the hitbox itself, and a hitbox saved as its own scene is checked where it is used.
        if (!AutoStartWithDefault || EntityLookup.FindRoot(this) != null || GetParent()?.GetScript().As<Script>() != null
            || (IsInsideTree() && GetTree().EditedSceneRoot == this))
        {
            return warnings;
        }

        return [.. warnings, "Auto Start With Default waits for this hitbox to be initialized, and nothing here does that, "
                             + "so it never attacks. Put an EntityCore beside it."];
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_endPending)
        {
            EndAttack();
            return;
        }

        if (_pendingOverlapRetries > 0 && Monitoring)
        {
            _pendingOverlapRetries--;
            ProcessOverlappingAreas();
        }

        if (!IsActive) { return; }
        if (!IsContinuous)
        {
            if (Monitoring) { RetryRefusedHits(); }
            return;
        }

        // A pending end ends the walk: the pass in flight lands, and no later fire starts this frame.
        for (int n = _tickClock.Advance(delta, ContinuousTickInterval); n > 0 && IsActive && !_endPending; n--)
        {
            ProcessContinuousTick();
        }
    }

    /// <summary>Offers this attack's hit again to each target that refused it and can be hit now, if the two still overlap.</summary>
    private void RetryRefusedHits()
    {
        // A hit can end the attack, which empties the list under the walk.
        for (int i = _refusedBy.Count - 1; i >= 0 && i < _refusedBy.Count; i--)
        {
            var hurtbox = _refusedBy[i];
            if (!IsInstanceValid(hurtbox) || _hitHurtboxes.Contains(hurtbox) || !hurtbox.CanReceiveHit() || !OverlapsArea(hurtbox)) { continue; }
            TryHitHurtbox(hurtbox);
        }
    }

    private void ProcessContinuousTick()
    {
        // A SHARED registry is cleared here too, by design: continuous mode's whole contract is
        // re-hitting on a tick cadence, and a ledger that outlived the tick would cap the volume
        // at one hit per target for its entire life.
        _hitHurtboxes.Clear();
        ProcessOverlappingAreas();
    }
    #endregion

    #region Public API

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.UseSharedHitRegistry"/>. Replaces the private per-instance
    /// hit-debounce set with a SHARED registry so a GROUP of hitboxes deduplicates hits across the group:
    /// at most one hit per target across every hitbox sharing the registry.
    /// </summary>
    /// <remarks>
    /// The SHARER owns the set's lifetime: once injected, this hitbox never clears it on
    /// <see cref="StartAttack"/> or <see cref="EndAttack"/>, so the debounce spans as many attack windows
    /// as the sharer keeps the set alive. Continuous mode still clears per tick. Call BEFORE activation,
    /// and call <see cref="ReleaseSharedHitRegistry"/> when the span ends — a hitbox left holding a spent
    /// registry can never hit those targets again.
    /// </remarks>
    public void UseSharedHitRegistry(HashSet<HurtboxComponent2D> registry)
    {
        if (registry == null) { return; }
        _hitHurtboxes = registry;
        _ownsHitLedger = false;
    }

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.ReleaseSharedHitRegistry"/>. Hands a shared registry back
    /// to its injector and restores this hitbox's own private per-attack ledger, so
    /// <see cref="StartAttack"/>/<see cref="EndAttack"/> clear it again. Idempotent, and safe on a hitbox
    /// that never shared: it simply starts a fresh ledger.
    /// </summary>
    public void ReleaseSharedHitRegistry()
    {
        _hitHurtboxes = new HashSet<HurtboxComponent2D>();
        _ownsHitLedger = true;
    }

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.TryHitNode"/>. Resolves a hit against a target
    /// discovered by a channel OTHER than the Area2D broadphase — typically a swept physics contact,
    /// whose detection geometry is continuous while this component's is a discrete end-of-step
    /// sample. Routes through the same guards as an <see cref="OnAreaEntered"/> hit (self-hit,
    /// collision exceptions, capacity, interceptor, and the <c>_hitHurtboxes</c> debounce), so a
    /// target already hit during this attack is a no-op regardless of which channel saw it first.
    /// </summary>
    /// <param name="collider">The contacted node. A <see cref="HurtboxComponent2D"/> is taken as
    /// itself; otherwise its hurtbox descendant is resolved by <see cref="FindHurtbox"/>, so grouping
    /// the hurtbox under a presentation node does not silence this channel. A collider carrying no
    /// reachable hurtbox is a no-op.</param>
    /// <param name="continuous">True when the caller delivers one contact of a held source (mirrors 3D).</param>
    public void TryHitNode(Node2D collider, bool continuous = false)
    {
        if (FindHurtbox(collider) is { } hurtbox) { TryHitHurtbox(hurtbox, continuous); }
    }

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.FindHurtbox"/>. The hurtbox a contact on
    /// <paramref name="collider"/> reaches. A collider that is itself a <see cref="HurtboxComponent2D"/>
    /// is taken as itself; otherwise its hurtbox descendants are searched breadth-first, so grouping
    /// them under a presentation node does not hide them, and the first found stands in. A hurtbox
    /// queued for deletion, or whose shapes are all disabled, is never the one: no detector reaches
    /// it. Null when the collider holds none. Unlike the 3D twin it takes no strike origin to rank
    /// several hurtboxes by: no 2D consumer has one.
    /// </summary>
    public static HurtboxComponent2D? FindHurtbox(Node2D collider)
    {
        if (collider is HurtboxComponent2D self) { return self; }

        var pending = new Queue<Node>();
        pending.Enqueue(collider);
        while (pending.Count > 0)
        {
            var node = pending.Dequeue();
            for (int i = 0; i < node.GetChildCount(); i++)
            {
                var child = node.GetChild(i);
                pending.Enqueue(child);
                if (child is HurtboxComponent2D candidate && CanBeStruck(candidate)) { return candidate; }
            }
        }
        return null;
    }

    private static bool CanBeStruck(HurtboxComponent2D hurtbox)
        => !hurtbox.IsQueuedForDeletion() && !HasOnlyDisabledShapes(hurtbox);

    // Shape nodes directly under the hurtbox, else one level down, as the 3D shape walk reads them.
    private static bool HasOnlyDisabledShapes(Node2D hurtbox)
    {
        bool anyShape = false;
        for (int i = 0; i < hurtbox.GetChildCount(); i++)
        {
            var child = hurtbox.GetChild(i);
            if (IsShapeNode(child, ref anyShape)) { return false; }
            if (child is not Node2D) { continue; }
            for (int j = 0; j < child.GetChildCount(); j++)
            {
                if (IsShapeNode(child.GetChild(j), ref anyShape)) { return false; }
            }
        }
        return anyShape;
    }

    private static bool IsShapeNode(Node node, ref bool anyShape)
    {
        switch (node)
        {
            case CollisionShape2D shape:
                anyShape = true;
                return !shape.Disabled && shape.Shape != null;
            case CollisionPolygon2D polygon:
                anyShape = true;
                return !polygon.Disabled;
            default:
                return false;
        }
    }

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.ResolveHitTarget"/>. The entity a contact should be
    /// delivered to and attributed against: a swept contact can terminate on a
    /// <see cref="HurtboxComponent2D"/> area itself, and <see cref="TryHitNode"/> resolves DOWNWARD.
    /// Returns <paramref name="collider"/> unchanged when it is not a hurtbox, or when the hurtbox
    /// carries no <c>Owner</c>.
    /// </summary>
    public static Node2D ResolveHitTarget(Node2D collider)
        => collider is HurtboxComponent2D hurtbox && hurtbox.Owner is Node2D owner ? owner : collider;

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.ClearHitEntry"/>. Forgets that this attack has already
    /// hit <paramref name="collider"/>, so the next <see cref="TryHitNode"/> against it is treated as a
    /// first hit. For a sustained source that owns its own per-target timing. Delivery is not performed
    /// here — the caller still goes through <see cref="TryHitNode"/>, so every other guard applies as it
    /// does to a first hit, and capacity is NOT refunded. A target with no hurtbox, or one never hit, is
    /// a no-op.
    /// </summary>
    public void ClearHitEntry(Node2D collider)
    {
        if (FindHurtbox(collider) is { } hurtbox) { _hitHurtboxes.Remove(hurtbox); }
    }

    public void StartAttack(IAttackPayload payload)
    {
        if (!IsInitialized)
        {
            Shared.JmoLogger.Warning(this, "StartAttack BLOCKED - not initialized!");
            return;
        }

        CurrentPayload = payload;
        _endPending = false;
        if (_ownsHitLedger) { _hitHurtboxes.Clear(); }
        _refusedBy.Clear();
        _tickClock.Reset();

        OnAttackStarted?.Invoke();

        Shared.JmoLogger.Debug(this, $"[Impact] StartAttack - pre-Activate Monitoring={Monitoring}");
        Activate();
        Shared.JmoLogger.Debug(this, $"[Impact] StartAttack - post-Activate Monitoring={Monitoring} (deferred, actual change next frame)");

        _pendingOverlapRetries = PendingOverlapRetryFrames;
    }

    public void EndAttack()
    {
        _endPending = false;
        if (!IsInitialized || !IsActive) { return; }

        // Captured before the clear — subscribers of OnAttackFinished cannot read the count,
        // which is why the outcome needs its own signal rather than a property.
        int hitsThisAttack = _hitHurtboxes.Count + _refusedBy.Count;

        CurrentPayload = null;
        if (_ownsHitLedger) { _hitHurtboxes.Clear(); }
        _refusedBy.Clear();

        Deactivate();

        OnAttackResolved?.Invoke(hitsThisAttack);
        OnAttackFinished?.Invoke();
    }

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.EndAttackAtFrameEnd"/>. Ends the attack at the next
    /// physics step, for an owner that died. A hit already in flight still lands, but the hitbox
    /// starts no further continuous tick or overlap retry. A new attack started before that step
    /// is left alone.
    /// </summary>
    public void EndAttackAtFrameEnd()
    {
        if (!IsActive || _endPending) { return; }

        _endPending = true;
    }

    /// <summary>
    /// Resets hitbox state for pool reuse. Called via IPoolResetable.
    /// CRITICAL: Clears accumulated event handlers — without this, Nth reuse
    /// fires N handlers per hit.
    /// </summary>
    public void OnPoolReset()
    {
        _pendingOverlapRetries = 0;
        _refusedBy.Clear();
        _endPending = false;

        OnHitRegistered = delegate { };
        OnAttackStarted = delegate { };
        OnAttackFinished = delegate { };
        OnAttackResolved = delegate { };

        // Clear interceptor for clean pool state.
        // Game-layer components (e.g., ReactionComponent) re-wire on each pool cycle.
        PayloadInterceptor = null;

        // Clear the factory source for clean pool state — the game-layer owner re-installs it on
        // pool acquire, mirroring the interceptor's re-wire contract.
        FactorySource = null;
        _noFoldTargetLatch = null;
        _unmarkedSlotDamageLatch = null;

        IsContinuous = false;
        ContinuousTickInterval = 0.1f;
        _attackSeq = null; // re-acquired hitbox re-derives from its new entity's seed

        if (!IsActive) { return; }

        CurrentPayload = null;
        // Release rather than clear: the next entity to acquire this hitbox is not the sharer, and
        // emptying a borrowed set would corrupt an injector that is still using it.
        ReleaseSharedHitRegistry();
        DeactivateImmediate();
    }

    /// <summary>Mirrors HitboxComponent3D. <paramref name="lineageOverride"/>, when supplied, makes the
    /// attack ADOPT that (seed, provenance) lineage instead of deriving one from this hitbox's blackboard —
    /// for detached hitboxes (e.g. one-shot spell VFX) that carry no blackboard and must inherit their
    /// origin's lineage rather than manufacture a Missing token.</summary>
    public void StartDefaultAttack(Node? attacker = null, Node? source = null, IStatProvider? stats = null,
        (int? Seed, SeedProvenance Provenance)? lineageOverride = null)
        => StartAttackWith(DefaultEffects, attacker, source, stats, lineageOverride);

    /// <summary>
    /// <see cref="StartDefaultAttack"/> for a swing that brings its own effects: <paramref name="effects"/> stand in for
    /// <see cref="DefaultEffects"/>. <see cref="FactorySource"/> still adds its own.
    /// </summary>
    public void StartAttackWith(IReadOnlyList<CombatEffectFactory> effects, Node? attacker = null, Node? source = null,
        IStatProvider? stats = null, (int? Seed, SeedProvenance Provenance)? lineageOverride = null)
    {
        attacker ??= Owner ?? this;
        source ??= this;

        var (attackSeed, provenance) = lineageOverride ?? NextAttackSeed();
        var payload = new CombatPayload(attacker, source, stats, attackSeed, provenance);

        // The slot is snapshotted ONCE per swing (mirrors HitboxComponent3D).
        var factorySource = FactorySource;
        var contributed = factorySource?.GetFactories();
        int contributedCount = contributed?.Count ?? 0;

        // Pre-pass: sum the slot's base-damage contributions and elect the fold target BEFORE any
        // effect is constructed, so exactly one DamageEffect (and one crit roll) is ever built.
        float contributedBase = 0f;
        bool hasContributions = false;
        for (int i = 0; i < contributedCount; i++)
        {
            if (contributed![i] is IDamageContributingFactory contributor)
            {
                hasContributions = true;
                // Contributions are NON-NEGATIVE by contract — one never subtracts from the swing.
                contributedBase += Mathf.Max(0f, contributor.ResolveBaseDamageContribution(stats));
            }
        }

        // The fold target is elected from the swing's own effects ONLY — a slot contribution has one
        // semantics on every host and is never promoted to target.
        int foldTargetIdx = -1;
        if (hasContributions)
        {
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i] is IDamageContributingFactory) { foldTargetIdx = i; break; }
            }
            if (foldTargetIdx < 0 && contributedBase > 0f)
            {
                LogFoldViolationOnce(ref _noFoldTargetLatch, factorySource,
                    $"factory source contributed {contributedBase} base damage but the swing's own effects have no damage-contributing fold target — contributions dropped (first offender shown; one report per source)");
                contributedBase = 0f;
            }
        }

        // Mirrors HitboxComponent3D: effectIdx (per slot) selects the crit seed/mode per effect, and
        // the SAME cursor spans the swing's own effects ++ contributed.
        int effectIdx = 0;
        for (int i = 0; i < effects.Count; i++)
        {
            var factory = effects[i];
            if (factory != null)
            {
                var seed = BuildEffectSeed(attackSeed, provenance, effectIdx);
                payload.AddEffect(i == foldTargetIdx && factory is IDamageContributingFactory target
                    ? target.CreateWithComposedBase(stats, seed,
                        target.ResolveBaseDamageContribution(stats) + contributedBase)
                    : factory.Create(stats, seed));
            }
            effectIdx++;
        }

        for (int i = 0; i < contributedCount; i++)
        {
            var factory = contributed![i];
            // A marked contributor already folded into the target: it consumes its index and
            // produces no effect of its own.
            if (factory != null && factory is not IDamageContributingFactory)
            {
                var effect = factory.Create(stats, BuildEffectSeed(attackSeed, provenance, effectIdx));
                if (effect is Effects.DamageEffect)
                {
                    LogFoldViolationOnce(ref _unmarkedSlotDamageLatch, factorySource,
                        $"factory source supplied '{factory.GetType().Name}', which produces a DamageEffect without implementing {nameof(IDamageContributingFactory)} — effect NOT added (its base damage must fold into the swing's one DamageEffect, which rolls crit once) (first offender shown; one report per source)");
                }
                else
                {
                    payload.AddEffect(effect);
                }
            }
            effectIdx++;
        }

        StartAttack(payload);
    }

    // Latches against the SNAPSHOTTED source, never the live property: a source that clears the
    // slot from inside GetFactories would otherwise compare null-to-null and silently suppress
    // the one report this fail-loud path exists to emit.
    private void LogFoldViolationOnce(ref IEffectFactorySource? latch, IEffectFactorySource? source, string message)
    {
        if (ReferenceEquals(latch, source)) { return; }
        latch = source;
        Shared.JmoLogger.Error(this, message);
    }

    /// <summary>Crit-resolution mode + lineage seed for one assembled effect (mirrors HitboxComponent3D):
    /// continuous → deferred per-hit (seed carries effectIdx); one-shot seeded → resolve now; unseeded → null.</summary>
    private EffectCreationSeed? BuildEffectSeed(int? attackSeed, SeedProvenance provenance, int effectIdx)
    {
        if (IsContinuous)
        {
            return EffectCreationSeed.ForDeferred(effectIdx);
        }
        if (provenance == SeedProvenance.Seeded && attackSeed.HasValue)
        {
            return EffectCreationSeed.ForResolved(
                Shared.SeedManager.DeriveChild(attackSeed.Value, Shared.SeedKinds.Crit, effectIdx));
        }
        return null;
    }

    /// <summary>
    /// Next per-attack lineage seed from this attacker's entity <see cref="Shared.SeedSequence"/>,
    /// reading EntitySeed LIVE from the blackboard and lazily (re)building the sequence. Mirrors
    /// HitboxComponent3D. Returns (null, Missing) when the attacker has no entity seed.
    /// </summary>
    private (int? Seed, SeedProvenance Provenance) NextAttackSeed()
    {
        if (_bb != null && _bb.TryGet<int>(BBDataSig.EntitySeed, out var entitySeed))
        {
            _attackSeq ??= new Shared.SeedSequence(entitySeed, Shared.SeedKinds.Attack);
            return (_attackSeq.Next(), SeedProvenance.Seeded);
        }
        return (null, SeedProvenance.Missing);
    }
    #endregion

    #region Core Logic

    private void Activate()
    {
        SetDeferred(PropertyName.Monitoring, true);
        SetDeferred(PropertyName.Monitorable, true);
        SetPhysicsProcess(true);
        IsActive = true;
    }

    private void ActivateImmediate()
    {
        Monitoring = true;
        Monitorable = true;
        SetPhysicsProcess(true);
        IsActive = true;
    }

    private void Deactivate()
    {
        IsActive = false;
        SetDeferred(PropertyName.Monitoring, false);
        SetDeferred(PropertyName.Monitorable, false);
        SetPhysicsProcess(false);
    }

    private void DeactivateImmediate()
    {
        IsActive = false;
        Monitoring = false;
        Monitorable = false;
        SetPhysicsProcess(false);
    }

    private void OnAreaEntered(Area2D area)
    {
        if (area is HurtboxComponent2D hurtbox)
        {
            TryHitHurtbox(hurtbox);
        }
    }

    private void ProcessOverlappingAreas()
    {
        if (!Monitoring)
        {
            Shared.JmoLogger.Debug(this, "[Impact] ProcessOverlappingAreas SKIPPED - Monitoring=false");
            return;
        }

        var areas = GetOverlappingAreas();
        Shared.JmoLogger.Debug(this, $"[Impact] ProcessOverlappingAreas found {areas.Count} overlapping areas");
        foreach (var area in areas)
        {
            if (area is HurtboxComponent2D hurtbox)
            {
                TryHitHurtbox(hurtbox);
            }
        }
    }

    /// <summary>
    /// 2D twin of <see cref="HitboxComponent3D.TryHitHurtbox"/>. Delivers a hit to
    /// <paramref name="hurtbox"/> through the same guards as <see cref="TryHitNode"/>, for a caller that
    /// already holds the hurtbox it resolved.
    /// </summary>
    public void TryHitHurtbox(HurtboxComponent2D hurtbox, bool continuous = false)
    {
        if (!IsActive || CurrentPayload == null)
        {
            Shared.JmoLogger.Debug(this, $"[Impact] TryHitHurtbox BLOCKED - IsActive={IsActive}, HasPayload={CurrentPayload != null}");
            return;
        }

        if (_selfHurtbox != null && hurtbox == _selfHurtbox)
        {
            Shared.JmoLogger.Debug(this, "[Impact] TryHitHurtbox BLOCKED - self-hit prevention");
            return;
        }

        if (HasCollisionExceptionWith(hurtbox.Owner))
        {
            Shared.JmoLogger.Debug(this, $"[Impact] TryHitHurtbox BLOCKED - collision exception with {hurtbox.Owner?.Name}");
            return;
        }

        if (!_hitHurtboxes.Add(hurtbox))
        {
            Shared.JmoLogger.Debug(this, "[Impact] TryHitHurtbox BLOCKED - already hit this target");
            return;
        }

        // Pre-hit Interception: filter payload via game-layer interceptor (if wired).
        // Original CurrentPayload is preserved for OnHitRegistered observers — the interceptor
        // only affects what ProcessHit sees. See HitboxComponent3D for the defensive-guard
        // rationale (null return / thrown exception both silently drop the hit otherwise).
        // Held in a local: a hit can end its own attack, which clears CurrentPayload before observers run.
        var payload = CurrentPayload;
        IAttackPayload payloadForProcessHit = payload;
        if (PayloadInterceptor != null)
        {
            try
            {
                var interceptResult = PayloadInterceptor.InterceptPayload(hurtbox, payload);
                if (interceptResult == null)
                {
                    Shared.JmoLogger.Error(this, $"PayloadInterceptor returned null (contract violation) — falling back to original payload");
                }
                else
                {
                    payloadForProcessHit = interceptResult;
                }
            }
            catch (System.Exception ex)
            {
                Shared.JmoLogger.Error(this, $"PayloadInterceptor threw {ex.GetType().Name}: {ex.Message} — falling back to original payload");
            }
        }

        bool wasAccepted = hurtbox.ProcessHit(payloadForProcessHit, continuous: IsContinuous || continuous);

        if (wasAccepted)
        {
            Shared.JmoLogger.Debug(this, $"[HIT] HIT ACCEPTED by {ResolveHitTarget(hurtbox).Name}");
            _refusedBy.Remove(hurtbox);
            // Always notify with the ORIGINAL payload — interceptor must not affect observers.
            OnHitRegistered?.Invoke(hurtbox, payload);
        }
        else
        {
            Shared.JmoLogger.Debug(this, $"[HIT] HIT REJECTED by {hurtbox.Owner?.Name}");
            RememberRefusal(hurtbox, continuous);
        }
    }

    /// <summary>2D twin of <see cref="HitboxComponent3D"/>'s rule: a refused hit is not used up.</summary>
    private void RememberRefusal(HurtboxComponent2D hurtbox, bool continuous)
    {
        _hitHurtboxes.Remove(hurtbox);
        if (IsContinuous || continuous || _refusedBy.Contains(hurtbox)) { return; }
        _refusedBy.Add(hurtbox);
    }

    /// <summary>
    /// Checks if this hitbox's owner has a collision exception with the target.
    /// Bridges Area2D detection with PhysicsBody2D collision exceptions — same
    /// architecture as the 3D variant.
    /// </summary>
    private bool HasCollisionExceptionWith(Node? target)
    {
        if (target == null)
        {
            Shared.JmoLogger.Warning(this, "HasCollisionExceptionWith: target (hurtbox.Owner) is null");
            return false;
        }

        if (Owner is ICombatExceptionProvider exceptionProvider)
        {
            var combatExceptions = exceptionProvider.CombatExceptionIds;
            if (combatExceptions != null && combatExceptions.Contains(target.GetInstanceId()))
            {
                return true;
            }
        }

        if (IsContinuous) { return false; }

        if (Owner is not PhysicsBody2D ownerBody || target is not PhysicsBody2D targetBody)
        {
            return false;
        }

        try
        {
            var exceptions = ownerBody.GetCollisionExceptions();
            return exceptions.Contains(targetBody);
        }
        catch
        {
            Shared.JmoLogger.Warning(this, "GetCollisionExceptions failed (Godot #77793 - freed body in exceptions list)");
            return false;
        }
    }
    #endregion
}
