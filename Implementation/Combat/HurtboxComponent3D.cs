using Godot;
using System.Diagnostics.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Jmodot.Core.Combat;
using Jmodot.Core.Components;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Identification;
using Jmodot.Core.Pooling;

namespace Jmodot.Implementation.Combat;

using Core.Movement;
using Implementation.AI.BB;
using Implementation.Shared;

/// <summary>
/// Represents the damageable zone of an entity.
/// Acts as a Gateway/Filter to the ICombatant found in the Blackboard.
/// </summary>
[GlobalClass]
public partial class HurtboxComponent3D : Area3D, IComponent, IBlackboardProvider, IPoolResetable
{
    // Per-attack hit-seed sequencer (composed; shared shape with HurtboxComponent2D). Cleared on
    // pool return via OnPoolReset. _warnedMissingSeed is the per-instance one-shot warn latch.
    private readonly HitSeedSequencer _hitSeeds = new();
    private bool _warnedMissingSeed;

    #region IBlackboardProvider Implementation
    /// <summary>
    /// Auto-registers this component with the blackboard during EntityNodeComponentsInitializer.
    /// </summary>
    public (StringName Key, object Value)? Provision => (BBDataSig.HurtboxComponent, this);
    #endregion

    #region Events
    /// <summary>
    /// Fired when a hit is successfully accepted and forwarded to the Combatant.
    /// </summary>
    public event Action<IAttackPayload, HitContext> OnHitReceived = delegate { };
    #endregion

    #region Configuration

    /// <summary>
    /// If true, this entity ignores all hits cheaply (Gatekeeper).
    /// </summary>
    [ExportGroup("State")]
    [Export] public bool IsInvulnerable { get; set; } = false;
    #endregion

    #region State
    public bool IsActive { get; private set; }
    private ICombatant? _combatant;
    #endregion

    #region IComponent Implementation
    public bool IsInitialized { get; private set; }

    public bool Initialize(IBlackboard bb)
    {
        // Retrieve the Combatant dependency directly from the Blackboard.
        // This ensures decoupling; the Hurtbox doesn't care *how* the Combatant is implemented.
        if (!bb.TryGet(BBDataSig.CombatantComponent, out _combatant))
        {
            // Fail initialization if the Brain (Combatant) is missing.
            return false;
        }

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        Activate();
    }
    public event Action Initialized = delegate { };

    public Node GetUnderlyingNode() => this;
    #endregion

    #region Godot Lifecycle
    public override void _Ready()
    {
    }
    #endregion

    #region Public API

    /// <summary>The combatant that hits on this hurtbox are forwarded to. Null before
    /// <see cref="Initialize"/>; check <see cref="CanReceiveHit"/> before acting on it.</summary>
    public ICombatant? Combatant => _combatant;

    /// <summary>
    /// Checks whether this hurtbox can currently accept a hit.
    /// Extracted from <see cref="ProcessHit"/> so callers (notably <see cref="HitboxComponent3D"/>'s
    /// payload-interception path) can pre-validate before invoking expensive interceptor logic.
    /// </summary>
    /// <returns>True if the hurtbox is active, initialized, has a combatant, and is not invulnerable.</returns>
    [MemberNotNullWhen(true, nameof(_combatant))]
    public bool CanReceiveHit()
    {
        if (!IsActive) { return false; }
        if (!IsInitialized || _combatant == null) { return false; }
        if (IsInvulnerable) { return false; }
        return true;
    }

    /// <summary>
    /// Resolves the per-hit lineage seed for an incoming attack. Reads the RECEIVER's EntitySeed
    /// LIVE from the combatant's blackboard (never cached — a pooled entity re-stamps its seed),
    /// then delegates the provenance 2×2 + counter to <see cref="HitSeedSequencer"/>. Fires one
    /// missing-seed warning per instance.
    /// </summary>
    private int? ResolveHitSeed(IAttackPayload payload)
    {
        int? receiverSeed = null;
        if (_combatant?.Blackboard != null && _combatant.Blackboard.TryGet<int>(BBDataSig.EntitySeed, out var rs))
        {
            receiverSeed = rs;
        }

        var hitSeed = _hitSeeds.ResolveHitSeed(payload.AttackSeed, payload.SeedProvenance, receiverSeed, out bool warnMissing);
        if (warnMissing && !_warnedMissingSeed)
        {
            JmoLogger.Warning(this,
                "[Lineage] Hurtbox could not derive a hit seed for a seeded/expected attack (missing attack seed or receiver EntitySeed) — this hit is non-deterministic.");
            _warnedMissingSeed = true;
        }
        return hitSeed;
    }

    // The hit ledgers that name this body. Weakly held: a body that is never pooled would otherwise keep
    // every ledger that ever struck it.
    private readonly ConditionalWeakTable<HashSet<HurtboxComponent3D>, object?> _namedIn = new();

    internal void NameIn(HashSet<HurtboxComponent3D> ledger) => _namedIn.AddOrUpdate(ledger, null);

    /// <summary>
    /// Resets per-attack hit-seed counters and the warn latch for clean pool reuse, and drops this body out
    /// of every hit ledger: its next life has not been struck.
    /// </summary>
    public void OnPoolReset()
    {
        foreach (var named in _namedIn) { named.Key.Remove(this); }
        _namedIn.Clear();
        _hitSeeds.Reset();
        _warnedMissingSeed = false;
    }

    /// <summary>
    /// Called DIRECTLY by HitboxComponent3D.
    /// This is the receiving end of the Handshake.
    /// </summary>
    /// <param name="impactDirection">The direction the blow travelled, when the attacker knows it and
    /// the geometry cannot say. Carried on the context verbatim — it never displaces the inferred
    /// <see cref="HitContext.HitDirection"/>, so knockback is untouched by supplying it.</param>
    /// <param name="continuous">True when this hit is one contact of a held source; carried on the
    /// context as <see cref="HitContext.Continuous"/>.</param>
    /// <returns>True if the hit was processed, False if rejected.</returns>
    public bool ProcessHit(IAttackPayload payload, Vector3? impactDirection = null, bool continuous = false)
    {
        if (!CanReceiveHit()) { return false; }

        // 3. Context Creation
        // Maps the Payload Source to the Context so effects know what hit them.
        Vector3 epicenter = GetEpicenterPosition(payload.Source);
        // Resolve the hit seed once, BEFORE the context — the fallback knockback direction derives from it
        // and the context carries the same value (no double-resolve / no sequence double-advance).
        int? hitSeed = ResolveHitSeed(payload);
        HitContext context = new HitContext
        {
            Attacker = payload.Attacker,
            Source = payload.Source,
            HitDirection = CalculateHitDirection(payload.Source, hitSeed),
            ImpactVelocity = CalculateImpactVelocity(payload),
            ClosingSpeed = CalculateClosingSpeed(payload),
            EpicenterPosition = epicenter,
            EpicenterForward = GetEpicenterForward(payload.Source),
            DistanceFromEpicenter = GlobalPosition.DistanceTo(epicenter),
            HitSeed = hitSeed,
            ImpactDirection = impactDirection,
            Continuous = continuous,
        };

        // 3.5. Effectiveness-resolution consultation
        // If the project wired CombatFactoryDefaults.EffectivenessResolver, resolve the incoming
        // magnitude scale for this (attacker, defender) pair once. Null resolver → 1.0f (neutral).
        // Resolved BEFORE the reaction consult so the operand can be threaded into it — reaction
        // outcomes must see the same immunity the damage effects do.
        float magnitudeScale = IncomingMagnitude.Resolve(payload.Source ?? payload.Attacker, _combatant);

        // 3.6. Reaction-resolver consultation (A2)
        // If the project wired CombatFactoryDefaults.ReactionResolver, query for matching
        // reactions (e.g., shatter on frozen, oil+fire→explosion). Outcomes apply via
        // the resolver's project-side machinery; the resolver returns a (possibly
        // damage-stripped) payload to forward when an Exclusive reaction matched.
        // No resolver wired → null returned → fall through to forward original payload.
        var payloadToForward = ConsultReactionResolver(payload, context, magnitudeScale);

        // 4. Forward to Brain
        // The Combatant executes the logic defined in the (possibly filtered) effects.
        // incomingMagnitudeScale scales the damage-bearing effects for this hit.
        _combatant.ProcessPayload(payloadToForward, context, magnitudeScale);

        // 5. Feedback
        // Notify with the ORIGINAL payload — interceptor/resolver-side filtering must not
        // affect downstream observers (e.g., post-hit VFX hooks reading base damage).
        OnHitReceived?.Invoke(payload, context);
        return true;
    }

    /// <summary>
    /// Consult <see cref="CombatFactoryDefaults.ReactionResolver"/> for matching reactions
    /// and apply outcomes. Returns the payload to forward to <see cref="ICombatant.ProcessPayload"/>
    /// — equal to <paramref name="payload"/> when no resolver is wired or no reactions matched;
    /// may be a damage-stripped wrapper when an Exclusive reaction matched.
    /// </summary>
    /// <param name="incomingMagnitudeScale">The effectiveness operand for this hit, resolved by
    /// <see cref="IncomingMagnitude.Resolve"/> BEFORE this call. Threaded to the resolver so
    /// damage-bearing outcomes honour absolute immunity; <c>1.0f</c> means unscaled.</param>
    private IAttackPayload ConsultReactionResolver(IAttackPayload payload, HitContext context, float incomingMagnitudeScale)
    {
        var resolver = CombatFactoryDefaults.ReactionResolver;
        if (resolver == null) { return payload; }

        // A reaction belongs to what touched, not to whoever made it: a caster with no element throws
        // things that have one. A body with no identity still meets the reactions that ask for none.
        var touching = payload.Source ?? payload.Attacker;
        var attackerIdentity = ResolveIdentity(touching) ?? new Identity();

        // Resolve defender Identity by walking up from the combatant's owner.
        var defenderNode = _combatant!.OwnerNode; // ProcessHit, the one caller, passed CanReceiveHit.
        var defenderIdentity = ResolveIdentity(defenderNode);
        if (defenderIdentity == null) { return payload; }

        // Pull active status tags from the defender's StatusEffectComponent (BB-registered).
        var activeTags = ResolveDefenderActiveTags();

        return resolver.ConsultAndApply(
            attackerIdentity,
            defenderIdentity,
            activeTags,
            touching,
            defenderNode,
            payload,
            context,
            incomingMagnitudeScale);
    }

    /// <summary>Resolve the identity of <paramref name="node"/> via the shared upward ancestor walk
    /// (<see cref="NodeExts.TryResolveIdentifiable"/>). Returns null if no provider is found.</summary>
    private static Identity? ResolveIdentity(Node? node)
        => node.TryResolveIdentifiable()?.GetIdentity();

    /// <summary>Aggregate the defender's currently-active <see cref="CombatTag"/>s from its
    /// <see cref="StatusEffectComponent"/> (looked up via the combatant's blackboard). Returns
    /// an empty list when no status component is registered (defenders without status state).</summary>
    private IReadOnlyList<CombatTag> ResolveDefenderActiveTags()
    {
        if (_combatant?.Blackboard == null) { return System.Array.Empty<CombatTag>(); }
        if (!_combatant.Blackboard.TryGet<StatusEffectComponent>(BBDataSig.StatusEffects, out var statusComp) || statusComp == null)
        {
            return System.Array.Empty<CombatTag>();
        }
        return statusComp.GetActiveTags();
    }
    #endregion
    #region Core Logic

    /// <summary>Lets hits land again after <see cref="Deactivate"/>.</summary>
    public void Activate()
    {
        if (IsActive) { return; }
        // Passive detection. We don't scan for others (Monitoring=False),
        // but we allow others to scan us (Monitorable=True).

        // SetDeferred ensures we don't crash if called during a physics callback.
        SetDeferred(PropertyName.Monitoring, false);
        SetDeferred(PropertyName.Monitorable, true);

        SetPhysicsProcess(true);
        IsActive = true;
    }

    /// <summary>No hit lands from this call on, for a body that stays in the tree while out of play, as in a pool.</summary>
    public void Deactivate()
    {
        if (!IsActive) { return; }
        IsActive = false;
        // SetDeferred ensures we don't crash if called during a physics callback.
        SetDeferred(PropertyName.Monitoring, false);
        SetDeferred(PropertyName.Monitorable, false);
        SetPhysicsProcess(false);
    }
    private Vector3 CalculateHitDirection(Node source, int? knockbackSeed)
    {
        // 1. VELOCITY BASED (for projectiles - direction they're traveling)
        if (source is IVelocityProvider3D velocityProvider && velocityProvider.LinearVelocity.LengthSquared() > 0.01f)
        {
            return velocityProvider.LinearVelocity.Normalized();
        }

        if (source is CharacterBody3D cb && cb.Velocity.LengthSquared() > 0.01f)
        {
            return cb.Velocity.Normalized();
        }

        if (source is RigidBody3D rb && rb.LinearVelocity.LengthSquared() > 0.01f)
        {
            return rb.LinearVelocity.Normalized();
        }

        if (source is StaticBody3D sb && sb.ConstantLinearVelocity.LengthSquared() > 0.01f)
        {
            return sb.ConstantLinearVelocity.Normalized();
        }

        // 2. POSITION BASED (for AOE/explosions - push away from epicenter)
        if (source is Node3D source3D)
        {
            Vector3 direction = GlobalPosition - source3D.GlobalPosition;
            if (direction.LengthSquared() > 0.01f)
            {
                return direction.Normalized();
            }
        }

        // 3. FALLBACK: deterministic random XZ direction when no velocity/position anchor exists
        // (e.g. standing directly on an explosion). Derived from this hit's lineage seed so the push is
        // reproducible; UnseededByDesign when the hit has no seed (never NonDeterministic, the debt marker).
        var fallbackRng = knockbackSeed.HasValue
            ? new JmoRng(SeedManager.DeriveChild(knockbackSeed.Value, SeedKinds.Knockback))
            : JmoRng.UnseededByDesign();
        return fallbackRng.GetRndVector3ZeroY();
    }

    private Vector3 CalculateImpactVelocity(IAttackPayload payload)
    {
        var source = payload.Source;

        // A lunge, leap or chase is part of the attacker's own swing, and the authored force already is that swing.
        if (ReferenceEquals(source, payload.Attacker)) { return Vector3.Zero; }

        // 1. Check for Interface (Preferred)
        if (source is Core.Movement.IVelocityProvider3D velocityProvider)
        {
            return velocityProvider.LinearVelocity;
        }

        // 2. Legacy Fallback (Casting)
        if (source is CharacterBody3D cb) { return cb.Velocity; }
        if (source is RigidBody3D rb) { return rb.LinearVelocity; }
        if (source is StaticBody3D sb) { return sb.ConstantLinearVelocity; }

        // 3. Default
        return Vector3.Zero;
    }

    private float? CalculateClosingSpeed(IAttackPayload payload)
    {
        if (ReferenceEquals(payload.Source, payload.Attacker)) { return null; }
        if (payload.Source is not (CharacterBody3D or RigidBody3D)) { return null; }

        var own = (_combatant?.OwnerNode as Node3D)?.ResolveArrivalVelocity() ?? Vector3.Zero;
        return (((Node3D)payload.Source).ResolveArrivalVelocity() - own).Length();
    }

    private Vector3 GetEpicenterPosition(Node source)
    {
        // Use the source's GlobalPosition as the epicenter.
        // For hitboxes, this is typically the center of the collision shape.
        if (source is Node3D source3D)
        {
            return source3D.GlobalPosition;
        }

        // Fallback to self position if source isn't 3D
        return GlobalPosition;
    }

    private Vector3 GetEpicenterForward(Node source)
    {
        // Source's local +Z axis in world space. Paired with HitDirection in
        // KnockbackForceResolver to compute cone-angle of incidence: an on-axis
        // hit from a -Z-facing source yields (-HitDirection).AngleTo(Basis.Z) = 0.
        if (source is Node3D source3D)
        {
            return source3D.GlobalTransform.Basis.Z;
        }

        return Vector3.Forward;
    }
    #endregion
}
