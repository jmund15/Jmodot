using Godot;
using System.Diagnostics.CodeAnalysis;
using System;
using Jmodot.Core.Combat;
using Jmodot.Core.Components;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Pooling;

namespace Jmodot.Implementation.Combat;

using Core.Movement;
using Implementation.AI.BB;
using Implementation.Shared;

/// <summary>
/// 2D twin of <see cref="HurtboxComponent3D"/>. Represents the damageable zone
/// of a 2D entity. Acts as a Gateway/Filter to the ICombatant found in the Blackboard.
/// Registers on the shared BBDataSig.HurtboxComponent key — consumers dispatch by
/// entity dimension.
/// </summary>
[GlobalClass]
public partial class HurtboxComponent2D : Area2D, IComponent, IBlackboardProvider, IPoolResetable
{
    // Per-attack hit-seed sequencer (composed; shared shape with HurtboxComponent3D).
    private readonly HitSeedSequencer _hitSeeds = new();
    private bool _warnedMissingSeed;

    #region IBlackboardProvider Implementation
    public (StringName Key, object Value)? Provision => (BBDataSig.HurtboxComponent, this);
    #endregion

    #region Events
    /// <summary>
    /// Fired when a hit is successfully accepted and forwarded to the Combatant.
    /// </summary>
    public event Action<IAttackPayload, HitContext2D> OnHitReceived = delegate { };
    #endregion

    #region Configuration
    /// <summary>On: every hit is ignored.</summary>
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
        if (!bb.TryGet(BBDataSig.CombatantComponent, out _combatant))
        {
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

    /// <summary>
    /// Checks whether this hurtbox can currently accept a hit.
    /// Extracted from <see cref="ProcessHit"/> so callers (notably <see cref="HitboxComponent2D"/>'s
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
    /// Resolves the per-hit lineage seed for an incoming attack — reads the RECEIVER's EntitySeed
    /// LIVE from the combatant's blackboard, then delegates to <see cref="HitSeedSequencer"/>.
    /// Fires one missing-seed warning per instance. Mirrors HurtboxComponent3D.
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

    /// <summary>Resets per-attack hit-seed counters + the warn latch for clean pool reuse.</summary>
    public void OnPoolReset()
    {
        _hitSeeds.Reset();
        _warnedMissingSeed = false;
    }

    /// <summary>
    /// Called DIRECTLY by HitboxComponent2D. Receiving end of the handshake.
    /// </summary>
    /// <param name="impactDirection">The direction the blow travelled, when the attacker knows it and
    /// the geometry cannot say (mirrors 3D). Carried on the context verbatim; it never displaces the
    /// inferred <see cref="HitContext2D.HitDirection"/>.</param>
    /// <param name="continuous">True when this hit is one contact of a held source (mirrors 3D).</param>
    public bool ProcessHit(IAttackPayload payload, Vector2? impactDirection = null, bool continuous = false)
    {
        if (!CanReceiveHit()) { return false; }

        Vector2 epicenter = GetEpicenterPosition(payload.Source);
        // Resolve once before the context — shared by the fallback knockback roll and the context (mirrors 3D).
        int? hitSeed = ResolveHitSeed(payload);
        HitContext2D context = new HitContext2D
        {
            Attacker = payload.Attacker,
            Source = payload.Source,
            HitDirection = CalculateHitDirection(payload, hitSeed),
            ImpactVelocity = CalculateImpactVelocity(payload),
            ClosingSpeed = CalculateClosingSpeed(payload),
            EpicenterPosition = epicenter,
            DistanceFromEpicenter = GlobalPosition.DistanceTo(epicenter),
            HitSeed = hitSeed,
            ImpactDirection = impactDirection,
            Continuous = continuous,
        };

        // Forward to Brain. The Combatant's ProcessPayload signature is dimension-
        // agnostic (consumes HitContext by reference); 2D callers pass HitContext2D
        // as the object — the effect pipeline can read it back by type if needed.
        // For strict dimension dispatch, ICombatant should eventually accept either
        // context type. For now we adapt by passing the 2D context through the
        // shared Node fields (Attacker, Source); direction/velocity are 2D-specific
        // and read from HitContext2D in 2D-aware effects.
        _combatant.ProcessPayload(payload, ToHitContext(context), IncomingMagnitude.Resolve(payload.Source ?? payload.Attacker, _combatant));

        OnHitReceived?.Invoke(payload, context);
        return true;
    }
    #endregion

    #region Core Logic

    private void Activate()
    {
        if (IsActive) { return; }
        SetDeferred(PropertyName.Monitoring, false);
        SetDeferred(PropertyName.Monitorable, true);
        SetPhysicsProcess(true);
        IsActive = true;
    }

    private void Deactivate()
    {
        if (!IsActive) { return; }
        IsActive = false;
        SetDeferred(PropertyName.Monitoring, false);
        SetDeferred(PropertyName.Monitorable, false);
        SetPhysicsProcess(false);
    }

    private Vector2 CalculateHitDirection(IAttackPayload payload, int? knockbackSeed)
    {
        var source = payload.Source;

        // 1. VELOCITY BASED (for projectiles - the way they came in). A swing goes the way it strikes.
        var travel = ReferenceEquals(source, payload.Attacker) && source is CharacterBody2D swinging
            ? StrikeOf(swinging)
            : source.ResolveArrivalVelocity2D();
        if (travel.LengthSquared() > 0.01f) { return travel.Normalized(); }

        // 2. POSITION BASED (AOE/explosions — push away from epicenter)
        if (source is Node2D source2D)
        {
            Vector2 direction = GlobalPosition - source2D.GlobalPosition;
            if (direction.LengthSquared() > 0.01f)
            {
                return direction.Normalized();
            }
        }

        // 3. FALLBACK: deterministic random direction derived from this hit's lineage seed (mirrors 3D);
        // UnseededByDesign when the hit has no seed (never NonDeterministic, the debt marker).
        var fallbackRng = knockbackSeed.HasValue
            ? new JmoRng(SeedManager.DeriveChild(knockbackSeed.Value, SeedKinds.Knockback))
            : JmoRng.UnseededByDesign();
        return fallbackRng.GetRndVector2();
    }

    // The attacker's movement counts as far as it drives into the target, and the rest of the push is straight away
    // from the attacker. So a lunge keeps its line, and stepping back or aside while striking never drags the target.
    private Vector2 StrikeOf(CharacterBody2D attacker)
    {
        var moving = attacker.Velocity;
        var away = GlobalPosition - attacker.GlobalPosition;
        if (away.LengthSquared() <= 0.01f) { return moving; }

        (moving, away) = (moving.Normalized(), away.Normalized());
        return away.Lerp(moving, Mathf.Max(0f, moving.Dot(away)));
    }

    // A lunge, leap or chase is part of the attacker's own swing, and the authored force already is that swing.
    private static Vector2 CalculateImpactVelocity(IAttackPayload payload)
        => ReferenceEquals(payload.Source, payload.Attacker) ? Vector2.Zero : payload.Source.ResolveArrivalVelocity2D();

    private float? CalculateClosingSpeed(IAttackPayload payload)
    {
        if (ReferenceEquals(payload.Source, payload.Attacker)) { return null; }
        if (payload.Source is not (CharacterBody2D or RigidBody2D)) { return null; }

        return (payload.Source.ResolveArrivalVelocity2D() - (_combatant?.OwnerNode).ResolveArrivalVelocity2D()).Length();
    }

    private Vector2 GetEpicenterPosition(Node source)
    {
        if (source is Node2D source2D)
        {
            return source2D.GlobalPosition;
        }
        return GlobalPosition;
    }

    /// <summary>
    /// Adapts a HitContext2D into a HitContext so the existing dimension-agnostic
    /// ICombatant.ProcessPayload surface can consume it. 2D-specific fields
    /// (HitDirection, ImpactVelocity, EpicenterPosition) are zero-padded on the
    /// 3D axes. 2D-aware effects should read the richer HitContext2D via the
    /// OnHitReceived event instead.
    /// </summary>
    private static HitContext ToHitContext(HitContext2D c) => HitContextAdapter.To3D(c);

    #endregion
}
