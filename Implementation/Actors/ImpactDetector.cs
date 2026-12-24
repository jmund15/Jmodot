namespace Jmodot.Implementation.Actors;

using System;
using System.Collections.Generic;
using Core.Actors;
using Core.AI.BB;
using Core.Combat;
using Core.Combat.Reactions;
using Core.Components;
using Core.Movement;
using Core.Pooling;
using Implementation.AI.BB;
using Implementation.Physics;
using Shared;

/// <summary>
/// Raw collision-event detector for character-body actors. Emits one
/// <see cref="Impacted"/> event per rising-edge collider contact whose pre-move
/// velocity exceeded <see cref="MinImpactSpeed"/>. Does not classify hits — consumers
/// query <see cref="ImpactInfo"/>'s normal-math helpers (geometry) or the project
/// Category system on <see cref="ImpactInfo.Collider"/> (identity).
/// </summary>
/// <remarks>
/// ORDERING CONTRACT: detection reads the slide collisions left behind by the movement
/// pump's <c>MoveAndSlide</c>, so this node's <c>_PhysicsProcess</c> must run AFTER the
/// movement pump in the same physics frame. Godot 4.3+ runs HIGHER
/// <c>ProcessPhysicsPriority</c> later, and the movement pumps sit at the default 0, so
/// <see cref="_physicsPriority"/> defaults to <see cref="Jmodot.Implementation.Shared.PhysicsOrder.AfterMovement"/> to land safely after them. A scene that
/// explicitly authors a non-zero <c>ProcessPhysicsPriority</c> wins — the export is only
/// the fallback, so an author who has reasoned about frame ordering is never clobbered.
/// </remarks>
[GlobalClass]
public partial class ImpactDetector : Node, IComponent, IBlackboardProvider, IPoolResetable
{
    public (StringName Key, object Value)? Provision => (BBDataSig.ImpactDetector, this);

    /// <summary>
    /// Pre-move velocity magnitude required for a contact to count as an impact. Against a fixed surface, whatever
    /// carries the body into it counts a second time, so a slow carry still slams and a slow walk does not.
    /// </summary>
    [Export(PropertyHint.Range, "0.1,100,0.1")]
    public float MinImpactSpeed { get; set; } = 6f;

    /// <summary>
    /// Physics-process priority. The detector reads slide collisions produced by the LAST
    /// <c>MoveAndSlide</c>, so it must run AFTER the movement pump within the same physics
    /// frame — a higher priority runs later (Godot 4.3+). Default sits above the priority-0
    /// movement pumps.
    /// </summary>
    [Export] private int _physicsPriority = PhysicsOrder.AfterMovement;

    /// <summary>
    /// Raised for each impact no absorber consumed. An impact an <see cref="IImpactAbsorber"/> consumed
    /// is logged but never raised.
    /// </summary>
    public event Action<ImpactInfo> Impacted = delegate { };

    private IImpactAbsorber? _absorber;

    private ICharacterController3D? _controller;
    private CharacterBody3D? _body;
    private CombatLog? _combatLog;
    private ExternalForceReceiver3D? _forceReceiver;

    private HashSet<ulong> _inContactLastFrame = new();
    private HashSet<ulong> _newContactsThisFrame = new();

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    /// <summary>
    /// Required: <see cref="BBDataSig.CharacterController"/> — the body is derived from it rather
    /// than from <see cref="BBDataSig.Agent"/>, which static props and beams legitimately set to a
    /// non-CharacterBody3D node. Soft: <see cref="BBDataSig.CombatLog"/> — when present, each
    /// rising-edge contact is also logged as an <see cref="ImpactResult"/> for HSM-side queryable
    /// lookback (WallImpactCondition); when absent the event-only path stays active.
    /// Soft: <see cref="BBDataSig.ExternalForceReceiver"/> — says what part of the speed carried the body.
    /// </summary>
    public bool Initialize(IBlackboard bb)
    {
        if (!bb.TryGet(BBDataSig.CharacterController, out _controller) || _controller == null)
        {
            JmoLogger.Debug(this, "[Impact] Required dependency BBDataSig.CharacterController not found");
            return false;
        }

        if (_controller.GetUnderlyingNode() is not CharacterBody3D body)
        {
            JmoLogger.Debug(this,
                "[Impact] Registered CharacterController is not backed by a CharacterBody3D — slide-collision "
                + "detection has no input.");
            _controller = null;
            return false;
        }

        _body = body;
        _inContactLastFrame.Clear();
        _newContactsThisFrame.Clear();

        bb.TryGet(BBDataSig.CombatLog, out _combatLog);
        bb.TryGet(BBDataSig.ExternalForceReceiver, out _forceReceiver);

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize() { }

    /// <summary>
    /// Takes the single absorber slot. Idempotent for the instance already held; a different instance
    /// is refused with an error and the first holder keeps the slot. The holder owns the slot's
    /// lifetime: <see cref="Initialize"/> and <see cref="OnPoolReset"/> leave it alone.
    /// </summary>
    public void SetAbsorber(IImpactAbsorber absorber)
    {
        if (_absorber == null || ReferenceEquals(_absorber, absorber))
        {
            _absorber = absorber;
            return;
        }

        JmoLogger.Error(this, "[Impact] The absorber slot is already held; a second absorber is refused. "
            + "Composition of several absorbers is not defined.");
    }

    /// <summary>Releases the slot only when <paramref name="absorber"/> holds it.</summary>
    public void ClearAbsorber(IImpactAbsorber absorber)
    {
        if (ReferenceEquals(_absorber, absorber))
        {
            _absorber = null;
        }
    }

    public Node GetUnderlyingNode() => this;

    public void OnPoolReset()
    {
        _inContactLastFrame.Clear();
        _newContactsThisFrame.Clear();
    }

    public override void _Ready()
    {
        // Runs-after-movement ordering contract (see class remarks). Only supply the
        // fallback — a scene-authored non-zero value is a deliberate ordering decision.
        PhysicsOrder.ApplyIfDefault(this, _physicsPriority);
        base._Ready();
    }

    public override void _PhysicsProcess(double delta)
    {
        // TODO(perf): swarm scenarios with N>30 actors will multiply slide-collision iteration cost.
        // If profiling shows this hot, add a generic [Export] bool Enabled toggle so consumers
        // can suspend detection — do NOT couple to any specific consumer (defeats the modular
        // impact contract). MinImpactSpeed already filters most trivial contacts pre-allocation.
        if (_controller == null || _body == null)
        {
            return;
        }

        _newContactsThisFrame.Clear();
        var preMoveSpeed = _controller.PreMoveVelocity.Length();

        var carry = _forceReceiver.IsValid() ? _forceReceiver!.RecentCarry : Vector3.Zero;

        if (preMoveSpeed + carry.Length() < MinImpactSpeed)
        {
            // Below threshold — no impacts qualify. Reset BOTH buffers so a future high-speed
            // re-contact with the same collider fires as a rising edge.
            _inContactLastFrame.Clear();
            _newContactsThisFrame.Clear();
            return;
        }

        var slideCount = _body.GetSlideCollisionCount();
        for (var i = 0; i < slideCount; i++)
        {
            var col = _body.GetSlideCollision(i);
            if (col?.GetCollider() is not Node3D collider)
            {
                continue;
            }

            var id = collider.GetInstanceId();
            if (_inContactLastFrame.Contains(id))
            {
                // Sustained contact — already-emitted this collider this contact-window.
                _newContactsThisFrame.Add(id);
                continue;
            }

            var normal = col.GetNormal();
            // What bears the other body along too is no part of the strike: two bodies in one current meet as at rest.
            bool givesWay = collider is CharacterBody3D or RigidBody3D;
            var shared = givesWay ? ImpactPhysics.BorneVelocity(collider) : Vector3.Zero;
            var velocity = _controller.PreMoveVelocity - shared;
            var speedAlongNormal = ImpactInfo.ComputeSpeedAlongNormal(velocity, normal);
            // Its own carry only: a body that runs by itself into one that is borne was carried by nobody.
            var carriedAlongNormal = carry == Vector3.Zero ? 0f
                : MathF.Min(ImpactInfo.ComputeSpeedAlongNormal(carry - shared, normal), speedAlongNormal);
            var approachSpeed = velocity.Length();
            if (approachSpeed + (givesWay ? 0f : carriedAlongNormal) < MinImpactSpeed) { continue; }

            _newContactsThisFrame.Add(id);
            var info = new ImpactInfo(speedAlongNormal, approachSpeed, normal, collider)
            {
                CarriedAlongNormal = carriedAlongNormal,
                GivesWay = givesWay,
            };
            Dispatch(info);
        }

        (_inContactLastFrame, _newContactsThisFrame) = (_newContactsThisFrame, _inContactLastFrame);
    }

    /// <summary>
    /// The consumption phase: offer the impact to the absorber, always log it (CombatLog is the HSM-side
    /// queryable lookback), and raise <see cref="Impacted"/> for sibling damage systems only when nothing consumed it.
    /// </summary>
    private void Dispatch(in ImpactInfo info)
    {
        var consumed = _absorber?.TryAbsorb(in info) ?? false;
        _combatLog?.Log(new ImpactResult(info));
        if (!consumed)
        {
            Impacted.Invoke(info);
        }
    }

    #region Test Helpers
#if TOOLS
    /// <summary>
    /// Test-only dispatch of a synthetic <see cref="ImpactInfo"/> through the same consumption phase as a real contact.
    /// Bypasses the velocity/slide-collision machinery so consumer-side tests can drive
    /// CapturedState's wall-impact transition (and similar) without setting up a full
    /// physics scene.
    /// </summary>
    /// <remarks>
    /// Wrapped in <c>#if TOOLS</c> per the project's test-helper convention so it does
    /// NOT ship in release builds. C# events can only be invoked from within their
    /// declaring class — this is the formal escape hatch.
    /// </remarks>
    internal void EmitImpactedForTesting(ImpactInfo info)
    {
        Dispatch(info);
    }
#endif
    #endregion
}

/// <summary>
/// Raw collision facts emitted by <see cref="ImpactDetector"/>. No classification —
/// geometry queried via dot-product helpers; identity queried via the project's
/// Category system on <see cref="Collider"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>SpeedAlongNormal</c> semantics: the magnitude of the pre-move velocity component
/// along the contact normal (perpendicular impact severity), clamped to ≥0 — NOT the body's
/// total speed. A grunt sliding horizontally on the floor reports near-zero
/// SpeedAlongNormal because the velocity is perpendicular to the floor normal. Use
/// <see cref="ComputeSpeedAlongNormal"/> at construction time.
/// </para>
/// <para>
/// <c>ApproachSpeed</c> is the body's TOTAL pre-collision speed, which
/// <c>SpeedAlongNormal</c> is the perpendicular component of. The pair is what separates
/// angle from severity — a fast glancing scrape and a slow head-on hit are
/// indistinguishable from <c>SpeedAlongNormal</c> alone — and it lives here rather than on
/// the log-channel record so both of the detector's channels describe the contact with the
/// same facts. An event-side consumer can compute <see cref="ApproachDegrees"/> without
/// reaching for the CombatLog.
/// </para>
/// </remarks>
public readonly record struct ImpactInfo(
    float SpeedAlongNormal,
    float ApproachSpeed,
    Godot.Vector3 Normal,
    Node3D Collider)
{
    /// <summary>
    /// How much of <c>SpeedAlongNormal</c> is a carry (a wave, a drag) driving the body into what it struck. What carries
    /// the other body too is in neither: two bodies on one carrier strike each other at what they differ by.
    /// </summary>
    public float CarriedAlongNormal { get; init; }

    /// <summary>
    /// Whether the thing struck is a body, which can be pushed, and not a fixed surface. A carry drives harder into what is
    /// fixed; into what gives way it is speed like any other.
    /// </summary>
    public bool GivesWay { get; init; }

    /// <summary>
    /// Angle between the body's travel and the contact normal, in degrees: 0° is dead-on, 90° a
    /// parallel graze. Never NaN and never infinite — a non-finite or non-positive approach
    /// speed reports 90°, a non-finite perpendicular component reports 90°, and an over-unity
    /// ratio saturates at 0° — so a consumer may compare it without guarding any of those.
    /// </summary>
    /// <remarks>
    /// Every degenerate input answers 90°, i.e. a graze, because the only consumers are gates
    /// shaped <c>ApproachDegrees &gt; MaxAllowed</c>. Reading a degenerate contact as a perfect
    /// hit would let it through the widest cone an author can set; answering NaN is worse still,
    /// since <c>NaN &gt; x</c> is false and the comparison silently stops rejecting anything.
    /// The sign test is written <c>!(x &gt; 0f)</c> rather than <c>x &lt;= 0f</c> precisely
    /// because the latter is FALSE for NaN and would fall through to the trig.
    /// </remarks>
    public float ApproachDegrees
        => !(ApproachSpeed > 0f) || !float.IsFinite(ApproachSpeed) || !float.IsFinite(SpeedAlongNormal)
            ? 90f
            : Mathf.RadToDeg(MathF.Acos(Math.Clamp(SpeedAlongNormal / ApproachSpeed, 0f, 1f)));

    /// <summary>
    /// Projects <paramref name="preMoveVelocity"/> onto the inverted contact normal
    /// (the direction the body was moving into the surface) and clamps to ≥0.
    /// </summary>
    /// <remarks>
    /// Contact normals in Godot point AWAY from the surface (out toward the colliding body).
    /// A body moving INTO the surface has velocity roughly OPPOSITE to the normal, so
    /// <c>velocity.Dot(normal)</c> is negative; negating gives a positive impact speed.
    /// The <see cref="MathF.Max"/> guard handles kinematic edge cases where the body is
    /// already exiting contact (positive dot → would otherwise produce a negative "impact").
    /// </remarks>
    public static float ComputeSpeedAlongNormal(Godot.Vector3 preMoveVelocity, Godot.Vector3 contactNormal)
        => MathF.Max(0f, -preMoveVelocity.Dot(contactNormal));

    /// <summary>True if the contact normal is closer to up than to horizontal (floor-like).</summary>
    public bool IsHorizontalSurface(float threshold = 0.7f) => Normal.Dot(Godot.Vector3.Up) > threshold;

    /// <summary>True if the contact normal is roughly perpendicular to up (wall-like).</summary>
    public bool IsWall(float threshold = 0.3f) => Math.Abs(Normal.Dot(Godot.Vector3.Up)) < threshold;

    /// <summary>True if the contact normal points down (ceiling-like).</summary>
    public bool IsCeiling(float threshold = 0.7f) => Normal.Dot(Godot.Vector3.Up) < -threshold;
}
