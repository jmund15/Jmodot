using System;
using System.Collections.Generic;
using Jmodot.Core.Combat;
using Jmodot.Core.Components;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Math;
using Jmodot.Core.Pooling;
using Jmodot.Core.Stats;
using Jmodot.Implementation.Combat.CapacityProviders;
using Jmodot.Implementation.Physics.Collision;
using GCol = Godot.Collections;
using Godot;

namespace Jmodot.Implementation.Combat;

using AI.BB;

/// <summary>
    /// A generic collision sensor that delivers attack payloads to Hurtboxes.
    ///
    /// Responsibilities:
    /// - Detect Overlaps (AreaEntered).
    /// - Debounce (Prevent multi-hits on the same frame/attack cycle).
    /// - Deliver Payload (Call Hurtbox.ProcessHit).
    ///
    /// Modes:
    /// - Standard: Hits target once per StartAttack().
    /// - Continuous: Hits targets repeatedly based on TickInterval.
    /// </summary>
    [GlobalClass]
    public partial class HitboxComponent3D : Area3D, IComponent, IBlackboardProvider, IPoolResetable
    {
        #region IBlackboardProvider Implementation
        /// <summary>
        /// Auto-registers this component with the blackboard during EntityNodeComponentsInitializer.
        /// Suppressed when <see cref="RegisterOnBlackboard"/> is false so an entity can carry a
        /// SECOND hitbox (e.g. a large AoE slam volume) referenced by explicit node reference
        /// without clobbering the primary hitbox on the shared <see cref="BBDataSig.HitboxComponent"/> key.
        /// </summary>
        public (StringName Key, object Value)? Provision
            => RegisterOnBlackboard ? (BBDataSig.HitboxComponent, this) : null;
        #endregion

        #region Events
        /// <summary>
        /// Fired when a hit is successfully validated and accepted by a hurtbox.
        /// Useful for spawning Hit VFX (Sparks, Blood) at the hitbox location.
        /// </summary>
        public event Action<HurtboxComponent3D, IAttackPayload> OnHitRegistered = delegate { };

        public event Action OnAttackStarted = delegate { };
        public event Action OnAttackFinished = delegate { };

        /// <summary>
        /// Fired as an attack window closes, carrying how many distinct hurtboxes it reached,
        /// one that refused the hit included, unless this hitbox hits again on its own. Zero means this hitbox reached nothing — the signal a miss/whiff response hangs on.
        /// <para>
        /// This reports what the HITBOX observed, not whether the attack connected: those differ
        /// whenever a consumer damages through another path. A punch that shakes an attached rider
        /// loose registers zero hits here because the interceptor suppresses the direct hit the shed
        /// already accounted for. Owning the "did it connect" predicate is the consumer's job;
        /// this event supplies the fact it reasons from.
        /// </para>
        /// <para>
        /// Fires after <see cref="Deactivate"/> and before <see cref="OnAttackFinished"/>, once per
        /// <see cref="EndAttack"/> that had an active window. Cleared by <see cref="OnPoolReset"/>
        /// like every other event here, so a pooled hitbox's subscribers must be re-attached per use.
        /// </para>
        /// </summary>
        public event Action<int> OnAttackResolved = delegate { };
        #endregion

        #region Configuration
        /// <summary>
        /// If true, targets remaining in the hitbox will be hit repeatedly.
        /// </summary>
        [ExportGroup("Hit Behavior")]
        [Export] public bool IsContinuous { get; set; } = false;

        /// <summary>
        /// Seconds between hits in Continuous mode. 0 = Every Physics Frame.
        /// </summary>
        [Export] public float ContinuousTickInterval { get; set; } = 0.1f;

        /// <summary>What a hit does when the attack is started without effects of its own.</summary>
        [Export] public GCol.Array<CombatEffectFactory> DefaultEffects { get; set; } = new();

        /// <summary>
        /// If true, the hitbox will automatically start an attack using its DefaultEffects on Ready.
        /// </summary>
        [Export] public bool AutoStartWithDefault { get; set; } = false;

        /// <summary>
        /// When true (default), this hitbox registers itself on the shared
        /// <see cref="BBDataSig.HitboxComponent"/> blackboard key. Set false for a SECONDARY hitbox
        /// on an entity that already has a primary one (e.g. a boss's large slam AoE volume), so the
        /// two don't overwrite each other on the single-slot key — the secondary is then reached by
        /// explicit node reference instead.
        /// </summary>
        [Export] public bool RegisterOnBlackboard { get; set; } = true;

        /// <summary>
        /// Optional cap-rule providers. Every provider must return <c>true</c> for a hit to be
        /// accepted (logical AND / all-must-agree). When the array is empty or null, the hitbox
        /// is unlimited — current behavior is preserved for hitboxes that don't author providers.
        ///
        /// <para>
        /// In <see cref="IsContinuous"/> mode, <c>_acceptedHits</c> resets per tick alongside
        /// <c>_hitHurtboxes.Clear()</c>, so cap rules apply per-tick (e.g., "max 3 enemies stunned
        /// per tick" for a continuous AOE field).
        /// </para>
        ///
        /// <para>
        /// Mutable so spell wiring can swap providers at spawn time without re-authoring the
        /// shared body-template scene (matches <see cref="DefaultEffects"/>).
        /// </para>
        /// </summary>
        [Export] public GCol.Array<HitboxCapacityProvider3D>? CapacityProviders { get; set; } = new();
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
        public IPayloadInterceptor3D? PayloadInterceptor { get; set; }

        /// <summary>
        /// Optional runtime-wired source of ADDITIONAL effect factories for each swing, appended
        /// after <see cref="DefaultEffects"/> under this hitbox's single effect-index cursor.
        /// Null = today's behavior exactly. Queried once per <see cref="StartDefaultAttack"/>;
        /// cleared on pool reset, so a game-layer owner must re-install it on pool acquire.
        /// <para>
        /// <b>Ordering contract.</b> An <see cref="AutoStartWithDefault"/> hitbox assembles its
        /// swing as soon as it is both ready and initialized, so the source must be installed
        /// BEFORE then; installing it afterwards yields the already-assembled, un-augmented swing.
        /// </para>
        /// </summary>
        public IEffectFactorySource? FactorySource { get; set; }

        /// <summary>
        /// Optional veto on targets: a hurtbox this returns true for is never struck.
        /// Cleared on pool reset.
        /// </summary>
        public Predicate<HurtboxComponent3D>? Spares { get; set; }
        #endregion

        #region Private State

        private HurtboxComponent3D? _selfHurtbox = null;
        // Tracks targets hit during the current session/tick to prevent duplicates.
        // NOT readonly: UseSharedHitRegistry swaps in a group-shared set for cross-hitbox dedup.
        // _ownsHitLedger is false while that set is on loan: the set's lifetime is the injector's,
        // so start/end of an attack must not empty someone else's record.
        private HashSet<HurtboxComponent3D> _hitHurtboxes = new();
        // Targets that refused this attack's hit. An overlap is announced once, so nothing else offers it to them again.
        private readonly List<HurtboxComponent3D> _refusedBy = new();
        private bool _endPending;
        private bool _ownsHitLedger = true;
        // NOT readonly: IntervalClock is a mutable struct.
        private IntervalClock _tickClock = new();

        // Cap-rule state. _acceptedHits is the count consulted by CapacityProviders and
        // is incremented synchronously after each accepted hit. _cachedStatProvider is
        // pulled off the payload at StartAttack so providers don't traverse the payload
        // every CanAcceptMoreHits call. Both reset in OnPoolReset and (for _acceptedHits)
        // per-tick in continuous mode.
        private int _acceptedHits = 0;
        private IStatProvider? _cachedStatProvider = null;

        // Cached Blackboard REFERENCE (not the seed value) for reading the attacker's EntitySeed
        // live at attack assembly. _attackSeq is the per-entity attack counter — lazily built from
        // the live seed and nulled on pool reset so a re-acquired hitbox re-derives for its new entity.
        private IBlackboard? _bb;
        private Shared.SeedSequence? _attackSeq;

        // Each fold violation is an authoring mistake, not a per-swing event: latch on the offending
        // source instance so a continuous attack logs once, and a re-installed source can re-report.
        private IEffectFactorySource? _noFoldTargetLatch;
        private IEffectFactorySource? _unmarkedSlotDamageLatch;


        /// <summary>
        /// Number of physics frames to retry the pending overlap check.
        /// GetOverlappingAreas() needs the physics broadphase to update AFTER Monitoring=true,
        /// which can take 2-3 frames when spawned during physics callbacks (SetDeferred timing).
        /// Without retries, fast-moving SpawnEffect children miss targets they spawn inside of.
        /// </summary>
        private const int PendingOverlapRetryFrames = 3;
        #endregion

        #region IComponent Implementation
        public bool IsInitialized { get; private set; }

        public bool Initialize(IBlackboard bb)
        {
            _bb = bb;
            bb?.TryGet(BBDataSig.HurtboxComponent, out _selfHurtbox);

            // Hitbox is generally autonomous, receiving data from its controller.
            IsInitialized = true;
            Initialized();
            return true;
        }

        public void OnPostInitialize()
        {
            // Signal connection lives in _Ready() — it must happen once per node lifetime,
            // whereas this runs on every re-initialization (pool reuse).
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
            // Connect signal once - _Ready() only runs once per node lifetime (even with pooling)
            AreaEntered += OnAreaEntered;

            // Start "Cold" - use DEFERRED deactivation because _Ready() CAN run inside a physics
            // callback when AddChild() is called during OnAreaEntered signal chains
            // (e.g. SpawnOneShotSpellEffect.Spawn() during spell destruction).
            // Safe: IsActive=false is synchronous and guards TryHitHurtbox from phantom hits.
            Deactivate();

            if (AutoStartWithDefault && IsInitialized)
            {
                StartDefaultAttack();
            }
        }

        public override void _PhysicsProcess(double delta)
        {
            if (_endPending)
            {
                EndAttack();
                return;
            }

            // CRITICAL: Check for pending overlap scan FIRST (before early returns).
            // This catches targets that were already overlapping when the hitbox activated.
            // GetOverlappingAreas() needs the physics broadphase to sync after Monitoring=true.
            //
            // IMPORTANT: We must wait until Monitoring is ACTUALLY true before processing.
            // When spawned during physics callbacks (like SpawnEffect OnDestroy), the deferred
            // SetDeferred(Monitoring, true) may not have executed yet. Keep checking each frame.
            //
            // RETRY LOGIC: The broadphase can take 2-3 frames to register new overlaps after
            // Monitoring is enabled. We retry for PendingOverlapRetryFrames to catch overlaps
            // that the first check misses. Once a hit is registered, retries stop naturally
            // via the _hitHurtboxes debounce set (no double-hits).
            if (_pendingOverlapRetries > 0 && Monitoring)
            {
                _pendingOverlapRetries--;
                ProcessOverlappingAreas();
            }

            // Only continue if IsContinuous == true and StartAttack() was called.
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
            // Reset tracking to allow re-hitting targets inside the volume. A SHARED registry is
            // cleared here too, by design: continuous mode's whole contract is re-hitting on a
            // tick cadence, and a ledger that outlived the tick would cap the volume at one hit
            // per target for its entire life.
            _hitHurtboxes.Clear();
            // Reset cap counter so capacity rules apply per-tick (e.g., "max 3 per tick").
            _acceptedHits = 0;

            // Manually scan for targets currently inside.
            ProcessOverlappingAreas();
        }
        #endregion

        #region Public API

        /// <summary>
        /// Replaces this hitbox's private per-instance hit-debounce set with a SHARED registry, so a
        /// GROUP of hitboxes deduplicates hits ACROSS the group: at most one hit per target across every
        /// hitbox sharing the registry (instead of one-per-hitbox). Intended for multi-piece effects
        /// (e.g. a launch row where each art piece carries its own hitbox) that must not multi-hit a
        /// single target.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The SHARER owns the set's lifetime. Once injected, this hitbox never clears it on
        /// <see cref="StartAttack"/> or <see cref="EndAttack"/>, so the debounce spans as many attack
        /// windows as the sharer keeps the set alive — the seam a multi-window attack (a leap that
        /// bounces, closing and reopening its window) uses to damage a target once per SPAN rather than
        /// once per window. Continuous mode still clears per tick; see the tick comment.
        /// </para>
        /// <para>
        /// Call BEFORE activation (<see cref="StartAttack"/> / <see cref="StartDefaultAttack"/>), and
        /// call <see cref="ReleaseSharedHitRegistry"/> when the span ends — a hitbox left holding a spent
        /// registry can never hit those targets again.
        /// </para>
        /// </remarks>
        public void UseSharedHitRegistry(HashSet<HurtboxComponent3D> registry)
        {
            if (registry == null) { return; }
            _hitHurtboxes = registry;
            _ownsHitLedger = false;
        }

        /// <summary>
        /// Hands a shared registry back to its injector and restores this hitbox's own private
        /// per-attack ledger, so <see cref="StartAttack"/>/<see cref="EndAttack"/> clear it again.
        /// Idempotent, and safe on a hitbox that never shared: it simply starts a fresh ledger.
        /// </summary>
        public void ReleaseSharedHitRegistry()
        {
            _hitHurtboxes = new HashSet<HurtboxComponent3D>();
            _ownsHitLedger = true;
        }

        /// <summary>
        /// Resolves a hit against a target discovered by a channel OTHER than the Area3D broadphase
        /// — typically a swept physics contact (<c>MoveAndSlide</c>), whose detection geometry is
        /// continuous while this component's is a discrete end-of-step sample. Routes through the
        /// same guards as an <see cref="OnAreaEntered"/> hit (self-hit, collision exceptions,
        /// capacity, interceptor, and the <c>_hitHurtboxes</c> debounce), so a target already hit
        /// during this attack is a no-op regardless of which channel saw it first.
        /// </summary>
        /// <param name="collider">The contacted node. A <see cref="HurtboxComponent3D"/> is taken as
        /// itself; otherwise its hurtbox descendant is resolved by type, breadth-first, so grouping the
        /// hurtbox under a presentation node does not silence this channel. A collider that is neither
        /// is a no-op.</param>
        /// <param name="continuous">True when the caller delivers one contact of a held source (a
        /// beam's repeat tick). The hit is then stamped <see cref="HitContext.Continuous"/>, as every
        /// hit of an <see cref="IsContinuous"/> hitbox already is.</param>
        public void TryHitNode(Node3D collider, bool continuous = false)
        {
            if (FindHurtbox(collider) is { } hurtbox) { TryHitHurtbox(hurtbox, continuous); }
        }

        /// <summary>
        /// The hurtbox a contact on <paramref name="collider"/> reaches. A collider that is itself a
        /// <see cref="HurtboxComponent3D"/> is taken as itself; otherwise its hurtbox descendants are
        /// searched breadth-first, so grouping them under a presentation node does not hide them.
        /// With several, the first found stands in, unless <paramref name="strikeOrigin"/> is given:
        /// then the one whose shape surface is nearest that point, as the detector's overlap picks
        /// the hurtbox a strike reaches. A hurtbox queued for deletion, or whose shapes are all
        /// disabled, is never the one: no detector reaches it. Null when the collider holds none.
        /// Every contact looks the hurtbox up once and passes it on (<see cref="TryHitHurtbox"/>).
        /// </summary>
        public static HurtboxComponent3D? FindHurtbox(Node3D collider, Vector3? strikeOrigin = null)
            => strikeOrigin is { } origin
                ? FindHurtbox(collider, origin, static point => point)
                : FindHurtbox<Vector3>(collider, default, null);

        /// <summary>
        /// <see cref="FindHurtbox(Node3D, Vector3?)"/> for a caller whose strike origin costs something to
        /// compute: <paramref name="strikeOrigin"/> runs at most once, with <paramref name="state"/>, and only
        /// when the collider holds a second hurtbox to rank against the first. A collider with one hurtbox, or
        /// none, never pays for it. A non-capturing delegate allocates nothing per call.
        /// </summary>
        public static HurtboxComponent3D? FindHurtbox<TState>(
            Node3D collider, TState state, Func<TState, Vector3>? strikeOrigin)
        {
            if (collider is HurtboxComponent3D self) { return self; }

            Vector3 origin = default;

            HurtboxComponent3D? first = null;
            HurtboxComponent3D? nearest = null;
            float nearestDistSq = float.MaxValue;
            var pending = new Queue<Node>();
            pending.Enqueue(collider);
            while (pending.Count > 0)
            {
                var node = pending.Dequeue();
                for (int i = 0; i < node.GetChildCount(); i++)
                {
                    var child = node.GetChild(i);
                    pending.Enqueue(child);
                    if (child is not HurtboxComponent3D candidate || !CanBeStruck(candidate)) { continue; }
                    if (strikeOrigin == null) { return candidate; }

                    // A lone hurtbox needs no ranking: it is measured only once a second one appears.
                    if (first == null)
                    {
                        first = candidate;
                        continue;
                    }
                    if (nearest == null)
                    {
                        origin = strikeOrigin(state);
                        nearest = first;
                        nearestDistSq = DistanceSqToSurface(origin, first);
                    }
                    float distSq = DistanceSqToSurface(origin, candidate);
                    if (distSq >= nearestDistSq) { continue; }
                    nearest = candidate;
                    nearestDistSq = distSq;
                }
            }
            return nearest ?? first;
        }

        private static bool CanBeStruck(HurtboxComponent3D hurtbox)
            => !hurtbox.IsQueuedForDeletion() && !Physics.ShapeProximityCalculator.HasOnlyDisabledShapes(hurtbox);

        private static float DistanceSqToSurface(Vector3 origin, HurtboxComponent3D hurtbox)
            => origin.DistanceSquaredTo(Physics.ShapeProximityCalculator.GetClosestSurfacePointOnBody(origin, hurtbox));

        /// <summary>
        /// The entity a contact should be delivered to and attributed against. A cast or swept
        /// contact can terminate on a <see cref="HurtboxComponent3D"/> area itself, and every
        /// consumer of that contact wants the entity that owns it, so attribution reads the owner
        /// rather than the area. Returns <paramref name="collider"/>
        /// unchanged when it is not a hurtbox, or when the hurtbox carries no <c>Owner</c>
        /// (runtime-composed entities set it explicitly or not at all).
        /// </summary>
        public static Node3D ResolveHitTarget(Node3D collider)
            => collider is HurtboxComponent3D hurtbox && hurtbox.Owner is Node3D owner ? owner : collider;

        /// <summary>
        /// Forgets that this attack has already hit <paramref name="collider"/>, so the next
        /// <see cref="TryHitNode"/> against it is treated as a first hit. For a sustained source that
        /// owns its own per-target timing (a channelled beam). Clears ONE target's debounce entry; the
        /// existing wholesale clears (StartAttack/EndAttack/OnPoolReset/the continuous branch) are
        /// unchanged. Delivery is not performed here — the caller still goes through
        /// <see cref="TryHitNode"/>, so self-hit prevention, collision exceptions, capacity caps, the
        /// payload interceptor and <see cref="OnHitRegistered"/> all apply exactly as they do to a
        /// first hit. Capacity is NOT refunded: each re-tick consumes a hit against
        /// <see cref="CapacityProviders"/>, so a capped hitbox stops re-ticking once its cap is spent.
        /// A target with no hurtbox, or one never hit, is a no-op.
        /// </summary>
        public void ClearHitEntry(Node3D collider)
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
            _acceptedHits = 0;
            _cachedStatProvider = payload.Stats;

            // Once-per-StartAttack diagnostic: if cap providers are configured but the payload
            // brought no stats, providers that read stats (StatCapacityProvider3D) will fail-closed.
            // Surface this here rather than per-CanAcceptMoreHits call to avoid log spam.
            if (CapacityProviders != null && CapacityProviders.Count > 0 && _cachedStatProvider == null)
            {
                Shared.JmoLogger.Warning(this, "StartAttack with CapacityProviders but no IStatProvider on payload — stat-driven providers will fail-closed.");
            }

            OnAttackStarted?.Invoke();

            // Activate FIRST so that Monitoring=true is queued before ProcessOverlappingAreas.
            // Deferred calls execute in FIFO order.
            Shared.JmoLogger.Debug(this, $"[Impact] StartAttack - pre-Activate Monitoring={Monitoring}");
            Activate();
            Shared.JmoLogger.Debug(this, $"[Impact] StartAttack - post-Activate Monitoring={Monitoring} (deferred, actual change next frame)");

            // CRITICAL FIX: GetOverlappingAreas() requires the physics broadphase to update
            // AFTER Monitoring=true. When spawned during physics callbacks (SpawnEffect OnDestroy),
            // SetDeferred(Monitoring, true) executes at end-of-frame, but the broadphase doesn't
            // update until the NEXT physics tick. Fast-moving projectiles can leave the overlap zone
            // before the broadphase registers it. Retry for a few frames to catch the overlap.
            _pendingOverlapRetries = PendingOverlapRetryFrames;
        }

        /// <summary>
        /// Remaining physics frames to retry the overlap check.
        /// 0 = no pending check. Decremented each physics frame until an overlap is found or retries exhaust.
        /// </summary>
        private int _pendingOverlapRetries = 0;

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
            _acceptedHits = 0;
            _cachedStatProvider = null;

            Deactivate();

            OnAttackResolved?.Invoke(hitsThisAttack);
            OnAttackFinished?.Invoke();
        }

        /// <summary>
        /// Ends the attack at the next physics step, for an owner that died. A hit already in
        /// flight still lands (an overlap walk under way, an area signal yet to dispatch: the owner's
        /// death does not unmake the contact that killed it), but the hitbox starts no further
        /// continuous tick or overlap retry. A new attack started before that step is left alone.
        /// </summary>
        public void EndAttackAtFrameEnd()
        {
            if (!IsActive || _endPending) { return; }

            _endPending = true;
        }

        /// <summary>
        /// Resets hitbox state for pool reuse. Called automatically via IPoolResetable.
        /// Uses immediate (synchronous) deactivation since pool reset is NOT a physics callback.
        /// </summary>
        public void OnPoolReset()
        {
            _pendingOverlapRetries = 0;  // Clear pending scan for clean pool state
            _refusedBy.Clear();
            _endPending = false;

            // CRITICAL: Clear accumulated event handlers BEFORE the early return.
            // WireLandedHitImpact subscribes OnHitRegistered += each pool cycle.
            // Without clearing, Nth reuse fires N handlers per hit → N Destroy calls.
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
            Spares = null;
            _noFoldTargetLatch = null;
            _unmarkedSlotDamageLatch = null;

            // Reset continuous mode to export defaults for clean pool state.
            // WavePullEffectInstance re-sets these during OnInitialize each cast.
            IsContinuous = false;
            ContinuousTickInterval = 0.1f;

            // Reset cap state. Note: CapacityProviders array is [Export]-authored and persists
            // across pool cycles (it's the same scene's authored data); only the runtime counter
            // and cached stat reference need resetting.
            _acceptedHits = 0;
            _cachedStatProvider = null;
            _attackSeq = null; // re-acquired hitbox re-derives from its new entity's seed

            if (!IsActive) { return; }

            // Use immediate deactivation - OnPoolReset is called from pool management, not physics
            CurrentPayload = null;
            // Release rather than clear: the next entity to acquire this hitbox is not the sharer, and
            // emptying a borrowed set would corrupt an injector that is still using it.
            ReleaseSharedHitRegistry();
            DeactivateImmediate();
        }

        /// <summary>
        /// Creates a payload from the DefaultEffects list and starts an attack.
        /// </summary>
        /// <param name="attacker">The node responsible for the attack (defaults to Owner).</param>
        /// <param name="source">The specific object representing the attack (defaults to this Hitbox or Owner).</param>
        /// <param name="stats">The stat provider used to scale effect values (optional).</param>
        /// <param name="lineageOverride">When supplied, the attack ADOPTS this (seed, provenance) lineage
        /// instead of deriving one from this hitbox's own blackboard. Detached hitboxes that carry no
        /// blackboard (e.g. one-shot spell VFX) pass their origin's lineage here so the receiver derives a
        /// deterministic hit seed rather than warning on a manufactured Missing token.</param>
        public void StartDefaultAttack(Node? attacker = null, Node? source = null, IStatProvider? stats = null,
            (int? Seed, SeedProvenance Provenance)? lineageOverride = null)
        {
            attacker ??= Owner ?? this;
            source ??= this;

            var (attackSeed, provenance) = lineageOverride ?? NextAttackSeed();
            var payload = new CombatPayload(attacker, source, stats, attackSeed, provenance);

            // The slot is snapshotted ONCE per swing; the assembly loop reads this local, never the
            // property again, so mid-swing mutation lands on the next swing.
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

            // The fold target is elected from DefaultEffects ONLY — a slot contribution has one
            // semantics on every host and is never promoted to target.
            int foldTargetIdx = -1;
            if (hasContributions)
            {
                for (int i = 0; i < DefaultEffects.Count; i++)
                {
                    if (DefaultEffects[i] is IDamageContributingFactory) { foldTargetIdx = i; break; }
                }
                if (foldTargetIdx < 0 && contributedBase > 0f)
                {
                    LogFoldViolationOnce(ref _noFoldTargetLatch, factorySource,
                        $"factory source contributed {contributedBase} base damage but DefaultEffects has no damage-contributing fold target — contributions dropped (first offender shown; one report per source)");
                    contributedBase = 0f;
                }
            }

            // effectIdx advances per slot (including nulls) for index-stability against editor reordering;
            // it disambiguates the crit derivation when one hit carries multiple effects. The SAME cursor
            // spans DefaultEffects ++ contributed, so seed stability is a framework property.
            int effectIdx = 0;
            for (int i = 0; i < DefaultEffects.Count; i++)
            {
                var factory = DefaultEffects[i];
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

        /// <summary>
        /// Selects the crit-resolution mode + lineage seed for one assembled effect. A continuous hitbox
        /// re-applies the same payload every tick, so its crit must defer to per-hit apply time (the seed
        /// carries <paramref name="effectIdx"/> for the apply-time derivation). A one-shot attack resolves
        /// once here from the per-attack lineage (whole swing crits together); an unseeded attacker yields
        /// null so the factory falls back to <c>UnseededByDesign</c>.
        /// </summary>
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
        /// Next per-attack lineage seed from this attacker's entity <see cref="Shared.SeedSequence"/>.
        /// Reads EntitySeed LIVE from the blackboard (never cached) and lazily (re)builds the sequence,
        /// so a pooled hitbox re-acquired with a new entity seed derives a fresh per-attack stream.
        /// Returns (null, Missing) for attackers with no entity seed (e.g. unseeded environment hazards).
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

        /// <summary>
        /// Activates the hitbox using deferred property changes.
        /// REQUIRED when called from physics callbacks (_PhysicsProcess, AreaEntered, BodyEntered).
        /// </summary>
        /// <remarks>
        /// SetDeferred ensures we don't crash by modifying physics state during physics evaluation.
        /// The actual Monitoring/Monitorable changes happen at end of frame.
        /// </remarks>
        private void Activate()
        {
            SetDeferred(PropertyName.Monitoring, true);
            SetDeferred(PropertyName.Monitorable, true);
            SetPhysicsProcess(true);
            IsActive = true;
        }

        /// <summary>
        /// Activates the hitbox immediately (synchronous).
        /// Safe to use in: _Ready(), _Process(), ActivateFromPool(), Initialize().
        /// NOT safe in physics callbacks - use Activate() instead.
        /// </summary>
        private void ActivateImmediate()
        {
            Monitoring = true;
            Monitorable = true;
            SetPhysicsProcess(true);
            IsActive = true;
        }

        /// <summary>
        /// Deactivates the hitbox using deferred property changes.
        /// REQUIRED when called from physics callbacks.
        /// </summary>
        private void Deactivate()
        {
            IsActive = false;
            SetDeferred(PropertyName.Monitoring, false);
            SetDeferred(PropertyName.Monitorable, false);
            SetPhysicsProcess(false);
        }

        /// <summary>
        /// Deactivates the hitbox immediately (synchronous).
        /// Safe to use in: _Ready(), _Process(), ActivateFromPool(), Initialize().
        /// NOT safe in physics callbacks - use Deactivate() instead.
        /// </summary>
        private void DeactivateImmediate()
        {
            IsActive = false;
            Monitoring = false;
            Monitorable = false;
            SetPhysicsProcess(false);
        }

        private void OnAreaEntered(Area3D area)
        {
            if (area is HurtboxComponent3D hurtbox)
            {
                TryHitHurtbox(hurtbox);
            }
        }

        private void ProcessOverlappingAreas()
        {
            // Guard: GetOverlappingAreas() requires Monitoring to be enabled.
            if (!Monitoring)
            {
                Shared.JmoLogger.Debug(this, $"[Impact] ProcessOverlappingAreas SKIPPED - Monitoring=false");
                return;
            }

            // Check all currently overlapping areas.
            // Essential for "Spawn on top" or "Beam" logic.
            var areas = GetOverlappingAreas();
            Shared.JmoLogger.Debug(this, $"[Impact] ProcessOverlappingAreas found {areas.Count} overlapping areas");
            foreach (var area in areas)
            {
                if (area is HurtboxComponent3D hurtbox)
                {
                    TryHitHurtbox(hurtbox);
                }
            }
        }

        /// <summary>
        /// Delivers a hit to <paramref name="hurtbox"/> through the same guards as
        /// <see cref="TryHitNode"/>, for a caller that already holds the hurtbox it resolved.
        /// </summary>
        public void TryHitHurtbox(HurtboxComponent3D hurtbox, bool continuous = false)
        {
            if (!IsActive || CurrentPayload == null)
            {
                Shared.JmoLogger.Debug(this, $"[Impact] TryHitHurtbox BLOCKED - IsActive={IsActive}, HasPayload={CurrentPayload != null}");
                return;
            }

            // 1. Self-Hit Prevention
            if (_selfHurtbox != null && hurtbox == _selfHurtbox)
            {
                Shared.JmoLogger.Debug(this, "[Impact] TryHitHurtbox BLOCKED - self-hit prevention");
                return;
            }

            // 1.5 Collision Exception Synchronization
            // Area3D detection is independent of PhysicsBody3D collision exceptions.
            // This synchronizes Area3D combat with PhysicsBody3D exceptions (used for sibling spells).
            // The ATTACKER decides "I won't hit this target" - matches how collision exceptions work.
            if (HasCollisionExceptionWith(hurtbox.Owner))
            {
                Shared.JmoLogger.Debug(this, $"[Impact] TryHitHurtbox BLOCKED - collision exception with {hurtbox.Owner?.Name}");
                return;
            }

            if (Spares != null && Spares(hurtbox)) { return; }

            // 2. Capacity Cap Check (pre-accept)
            // All-must-agree: if any provider says "no more hits", deactivate the hitbox
            // and abort. Plain `for` loop, no LINQ — this runs every overlap (hot loop).
            if (!HasCapacityForAnotherHit())
            {
                Shared.JmoLogger.Debug(this, $"[Impact] TryHitHurtbox BLOCKED - capacity exhausted (acceptedHits={_acceptedHits})");
                Deactivate();
                return;
            }

            // 3. Debounce / Multi-Hit Check
            // If hurtbox is already in the set, we skip it.
            if (!_hitHurtboxes.Add(hurtbox))
            {
                Shared.JmoLogger.Debug(this, "[Impact] TryHitHurtbox BLOCKED - already hit this target");
                return;
            }
            hurtbox.NameIn(_hitHurtboxes);

            // 3. Pre-hit Interception: filter payload via game-layer interceptor (if wired).
            // The interceptor returns a (possibly empty) payload for ProcessHit, while
            // OnHitRegistered always receives the ORIGINAL CurrentPayload — this lets
            // post-hit observers (e.g., reaction systems) extract base damage even when
            // the interceptor filtered every effect from the ProcessHit-bound payload.
            // Defensive guards: contract says interceptor must NEVER return null, but a
            // null return or thrown exception would silently drop the hit AND debounce
            // the target (already in _hitHurtboxes) — both are diagnosis-hostile. Log
            // contract violations via JmoLogger.Error (which fails tests) and fall back
            // to the original payload so combat keeps making forward progress.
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

            // 4. The Handshake (Direct Method Call)
            bool wasAccepted = hurtbox.ProcessHit(payloadForProcessHit, continuous: IsContinuous || continuous);

            if (wasAccepted)
            {
                Shared.JmoLogger.Debug(this, $"[HIT] HIT ACCEPTED by {ResolveHitTarget(hurtbox).Name}");
                _refusedBy.Remove(hurtbox);
                // Always notify with the ORIGINAL payload — interceptor must not affect observers.
                OnHitRegistered?.Invoke(hurtbox, payload);

                // Capacity Cap Check (post-accept)
                // Re-evaluate after the accept so cap-of-1 hitboxes deactivate synchronously.
                // This blocks subsequent same-tick overlaps via the `IsActive` guard in TryHitHurtbox.
                _acceptedHits++;
                if (!HasCapacityForAnotherHit())
                {
                    Shared.JmoLogger.Debug(this, $"[Impact] Capacity exhausted post-accept (acceptedHits={_acceptedHits}) — deactivating hitbox.");
                    Deactivate();
                }
            }
            else
            {
                Shared.JmoLogger.Debug(this, $"[HIT] HIT REJECTED by {hurtbox.Owner?.Name}");
                RememberRefusal(hurtbox, continuous);
            }
        }

        /// <summary>
        /// A refused hit is not used up: the target may be struck again this attack. A hit that repeats on its own,
        /// a continuous hitbox's or a held source's, only needs the record cleared.
        /// </summary>
        private void RememberRefusal(HurtboxComponent3D hurtbox, bool continuous)
        {
            _hitHurtboxes.Remove(hurtbox);
            if (IsContinuous || continuous || _refusedBy.Contains(hurtbox)) { return; }
            _refusedBy.Add(hurtbox);
        }

        /// <summary>
        /// Iterate <see cref="CapacityProviders"/> and return true only if ALL providers
        /// permit another hit. Empty/null array → unlimited (true). Plain <c>for</c> loop
        /// (no LINQ) — this runs on every overlap and post-accept.
        /// </summary>
        private bool HasCapacityForAnotherHit()
        {
            if (CapacityProviders == null || CapacityProviders.Count == 0)
            {
                return true;
            }
            for (int i = 0; i < CapacityProviders.Count; i++)
            {
                var provider = CapacityProviders[i];
                if (provider == null) { continue; }
                if (!provider.CanAcceptMoreHits(_acceptedHits, _cachedStatProvider, Owner))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Checks if this hitbox's owner has a collision exception with the target.
        /// Returns true if the hit should be skipped.
        /// </summary>
        /// <remarks>
        /// This synchronizes Area3D (hitbox/hurtbox) detection with collision exceptions.
        /// AddCollisionExceptionWith() only affects physics (MoveAndSlide), not Area3D signals.
        /// This method bridges that gap for combat purposes.
        ///
        /// Checks two sources:
        /// 1. ICombatExceptionProvider.CombatExceptionIds - explicit combat-level exceptions (sibling spells)
        /// 2. PhysicsCollisionExceptionRegistry - managed mirror of physics exceptions (pierce pass-through)
        /// </remarks>
        private bool HasCollisionExceptionWith(Node? target)
        {
            // Guard: If target (hurtbox.Owner) is null, we can't check exceptions.
            // This can happen for programmatically-created nodes where Owner isn't set.
            if (target == null)
            {
                Shared.JmoLogger.Warning(this, "HasCollisionExceptionWith: target (hurtbox.Owner) is null");
                return false;
            }

            // 1. Check explicit combat exceptions first (sibling spells) - ALWAYS checked
            // ICombatExceptionProvider allows any owner to provide combat-level exceptions
            // without depending on physics exceptions which only work for PhysicsBody3D.
            if (Owner is ICombatExceptionProvider exceptionProvider)
            {
                var combatExceptions = exceptionProvider.CombatExceptionIds;
                if (combatExceptions != null && combatExceptions.Contains(target.GetInstanceId()))
                {
                    return true;
                }
            }

            // 2. Skip physics exception check in continuous mode.
            // Physics exceptions are added by PiercePhysicsStrategy for MoveAndSlide pass-through.
            // In continuous mode, the hitbox must re-hit targets each tick for sustained damage.
            if (IsContinuous) { return false; }

            // 3. Check physics collision exceptions (non-continuous only)
            // Both owner and target must be PhysicsBody3D for collision exceptions to apply
            if (Owner is not PhysicsBody3D ownerBody || target is not PhysicsBody3D targetBody)
            {
                return false;
            }

            // Consult the managed mirror instead of ownerBody.GetCollisionExceptions() — the engine
            // query enumerates stored RIDs and spams under Jolt when any paired body was freed.
            return PhysicsCollisionExceptionRegistry.HasException(ownerBody, targetBody);
        }
        #endregion

        #region Test Helpers
#if TOOLS
        /// <summary>Raises <see cref="OnHitRegistered"/> once without a hit, so a test can count its subscribers' runs.</summary>
        internal void _TestRaiseHitRegistered(HurtboxComponent3D hurtbox, IAttackPayload payload) => OnHitRegistered?.Invoke(hurtbox, payload);
#endif
        #endregion
    }
