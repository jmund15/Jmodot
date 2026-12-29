namespace Jmodot.Implementation.Interaction.Attachment;

using System;
using Godot;
using GCol = Godot.Collections;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Reactions;
using Jmodot.Core.Components;
using Jmodot.Core.Interaction;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Combat;
using Jmodot.Implementation.Shared;

/// <summary>
/// Shakes riders off a body that has no player to do it: every hit, launch and slam the body takes, every attack it makes,
/// and a slow struggle in between. Each spends force against grip exactly as the wizard's punch and casts do.
/// </summary>
/// <remarks>
/// <para>
/// A sustained hit shakes nothing. A rider's own bites are sustained, so a rider never throws itself off.
/// </para>
/// <para>
/// Required blackboard key: <see cref="BBDataSig.AttachmentHost"/>. Optional: <see cref="BBDataSig.CombatantComponent"/>
/// (without it no hit shakes a rider off) and <see cref="BBDataSig.StatusEffects"/>.
/// </para>
/// </remarks>
[GlobalClass, Tool]
public partial class AttachmentShakerComponent : Node, IComponent, IBlackboardProvider
{
    /// <summary>Force a hit of full weight spends on riders' grip. A lighter hit spends its share of it, and a rider comes
    /// off when its grip is spent.</summary>
    [Export] public float HitForce { get; private set; } = 4f;

    /// <summary>Force one of this body's own attacks spends. It throws one rider at most.</summary>
    [Export] public float AttackForce { get; private set; } = 3f;

    /// <summary>Force the body's struggling spends each second it is ridden, so no rider stays forever. 0 never struggles.</summary>
    [Export] public float StruggleForcePerSecond { get; private set; } = 0.125f;

    /// <summary>How hard a shaken rider is thrown, before the rider's own fling scale.</summary>
    [Export] public float ThrowForce { get; private set; } = 3f;

    /// <summary>While the body carries one of these statuses it cannot struggle. Hits still shake riders off.</summary>
    [Export] public GCol.Array<CombatTag> HeldStillBy { get; private set; } = new();

    private const float StruggleInterval = 0.5f;

    private IAttachmentHost _host = null!;
    private CombatantComponent? _combatant;
    private StatusEffectComponent? _status;
    private float _sinceStruggle;

    /// <inheritdoc />
    public (StringName Key, object Value)? Provision => (BBDataSig.AttachmentShaker, this);

    public override string[] _GetConfigurationWarnings() => ConfigWarnings.SetupFaults(this);

    /// <summary>The body lunged, swung or thrust along <paramref name="direction"/>: one rider may lose its hold.</summary>
    public void ShakeByAttack(Vector3 direction) => this.Shake(this.AttackForce, direction, instigator: null, maxSheds: 1);

    public override void _PhysicsProcess(double delta)
    {
        if (this._host.Attachments.Count == 0)
        {
            this._sinceStruggle = 0f;
            return;
        }

        if (this.IsHeldStill()) { return; }

        this._sinceStruggle += (float)delta;
        if (this._sinceStruggle < StruggleInterval) { return; }

        var force = this.StruggleForcePerSecond * this._sinceStruggle;
        this._sinceStruggle = 0f;
        this.Shake(force, Vector3.Zero, instigator: null, maxSheds: 1);
    }

    private bool IsHeldStill()
    {
        if (this._status == null) { return false; }

        foreach (var tag in this.HeldStillBy)
        {
            if (tag != null && this._status.HasTag(tag)) { return true; }
        }

        return false;
    }

    private void OnCombatResult(CombatResult result)
    {
        if (result is not HitReport { Sustained: false } hit) { return; }

        this.Shake(this.HitForce * hit.Weight, hit.Direction, hit.Attacker, maxSheds: 0);
    }

    private void Shake(float force, Vector3 direction, Node? instigator, int maxSheds)
    {
        if (!(force > 0f) || this._host.Attachments.Count == 0) { return; }

        // A blow throws riders the way it travelled, so its origin is on the side it came from. Without a direction the
        // origin is the body itself, and each rider leaves by the side it clings to.
        var along = new Vector3(direction.X, 0f, direction.Z);
        var blow = along.IsZeroApprox() ? Vector3.Zero : along.Normalized();
        this._host.ApplyShed(new ShedRequest(
            force,
            DamagePayload: null,
            ShedDamageScope.ShedOnly,
            this._host.HostEntity.GlobalPosition - (blow * BlowReach),
            instigator is not null && GodotObject.IsInstanceValid(instigator) ? instigator : null,
            ImpactDirection: along.IsZeroApprox() ? null : blow,
            AttackKnockbackForce: this.ThrowForce,
            MaxSheds: maxSheds));
    }

    /// <summary>Metres behind the body a blow is taken to come from: far enough that where a rider sits barely turns its throw.</summary>
    private const float BlowReach = 3f;

    #region IComponent

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    public override void _Ready() => this.SetPhysicsProcess(false);

    public bool Initialize(IBlackboard bb)
    {
        if (!bb.TryGet<AttachmentHostComponent3D>(BBDataSig.AttachmentHost, out var host) || host == null) { return false; }

        this._host = host;
        bb.TryGet<StatusEffectComponent>(BBDataSig.StatusEffects, out this._status);
        bb.TryGet<CombatantComponent>(BBDataSig.CombatantComponent, out this._combatant);
        this.IsInitialized = true;
        this.Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        this.BindWhileInTree<IAttachmentHost, Action<IAttachmentRider>>(this._host, this.OnRiderAttached,
            static (host, handler) => host.RiderAttached += handler, static (host, handler) => host.RiderAttached -= handler);
        this.BindWhileInTree<IAttachmentHost, Action<IAttachmentRider, DetachCause>>(this._host, this.OnRiderDetached,
            static (host, handler) => host.RiderDetached += handler, static (host, handler) => host.RiderDetached -= handler);
        if (this._combatant == null) { return; }

        // Hits reach this as impact reports, which need the profile.
        if (CombatFactoryDefaults.ImpactWeight == null) { HitReportSeam.TryWarnMissingProfile(this); }
        this.BindWhileInTree<CombatantComponent, Action<CombatResult>>(this._combatant, this.OnCombatResult,
            static (combatant, handler) => combatant.CombatResultEvent += handler,
            static (combatant, handler) => combatant.CombatResultEvent -= handler);
    }

    // Every creature carries this and few are ever ridden, so it ticks only while someone rides.
    private void OnRiderAttached(IAttachmentRider rider) => this.SetPhysicsProcess(true);

    private void OnRiderDetached(IAttachmentRider rider, DetachCause cause) => this.SetPhysicsProcess(this._host.Attachments.Count > 0);

    public Node GetUnderlyingNode() => this;

    #endregion
}
