using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.Components;
using Jmodot.Core.Pooling;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Actors;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.EffectDefinitions;
using Jmodot.Core.Combat.Reactions;
using Jmodot.Core.Stats;
using Jmodot.Core.Health;
using Jmodot.Core.Movement;
using Jmodot.Core.Visual.Animation.Sprite;
using Jmodot.Implementation.Actors;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Shared;

namespace Jmodot.Implementation.Combat;

/// <summary>
/// Handles knockback application for CharacterBody3D entities. Subscribes to
/// <see cref="CombatantComponent.CombatResultEvent"/> and delivers resolved pushes through
/// <see cref="IMovementProcessor3D"/>, optionally freezing the victim before launch.
///
/// REQUIRED BLACKBOARD DEPENDENCIES:
/// - BBDataSig.MovementProcessor (IMovementProcessor3D) — applies the impulse.
/// - BBDataSig.CombatantComponent (CombatantComponent) — source of combat events.
///
/// OPTIONAL BLACKBOARD DEPENDENCIES:
/// - BBDataSig.Stats (IStatProvider) — feeds <see cref="AttributeFloatDefinition"/> resolution
///   for <see cref="Stability"/> / <see cref="Mass"/>. ConstantFloatDefinition users sidestep this.
/// - BBDataSig.CombatLog (CombatLog) — receives a <see cref="KnockbackAppliedResult"/> entry every
///   time <see cref="ApplyKnockback"/> succeeds, so HSM transition conditions
///   (<see cref="Jmodot.Implementation.AI.HSM.TransitionConditions.KnockbackCondition"/>) can gate launch/stagger/ragdoll states off post-resistance
///   velocity-delta magnitude. Soft dep — null is acceptable; consumers without HSM
///   routing simply skip the audit-log write.
/// - BBDataSig.HealthComponent (IHealth) — a dead entity starts no hold; death during a hold
///   releases it and applies the pending push.
/// - BBDataSig.AnimationOrchestrator (IAnimationOrchestrator) — frozen for the hold's duration;
///   absent, only the drive freezes.
/// - BBDataSig.CharacterController (ICharacterController3D) — read by <see cref="VerticalPop"/> so a
///   body already rising is not lifted past <see cref="PopMaxSpeed"/>; absent, only pushes not yet
///   landed count.
/// - <see cref="Hold"/>'s SuppressWhileFlagKey (bool) — read each physics tick while holding;
///   true prevents or ends a hold.
/// </summary>
[GlobalClass, Tool]
public partial class KnockbackComponent3D : Node3D, IComponent, IBlackboardProvider, IKnockbackReceiver3D, IPoolResetable
{
	#region IBlackboardProvider Implementation
	public (StringName Key, object Value)? Provision => (BBDataSig.KnockbackComponent, this);
	#endregion

	#region SIGNALS

	/// <summary>
	/// Emitted when knockback is applied. Payload is in m/s velocity-delta units (consistent
	/// across CharacterBody and RigidBody regimes). <c>attributedSource</c> propagates the
	/// originating cause (e.g., the wizard who cast the spell) so HSM transition conditions,
	/// VFX, and audio can attribute-chain.
	/// </summary>
	[Signal] public delegate void KnockbackAppliedEventHandler(Vector3 direction, float magnitude, Node? attributedSource);

	#endregion

	#region DEPENDENCIES

	private IMovementProcessor3D _movementProcessor = null!;
	private CombatantComponent _combatant = null!;
	private IStatProvider? _statProvider; // Soft dep — null is acceptable for ConstantFloatDefinition users.
	private CombatLog? _combatLog;        // Soft dep — null is acceptable for HSM-less receivers.
	private ICharacterController3D? _controller; // Soft dep — see the class summary.
	private float _queuedLift;
	private ulong _queuedLiftFlush;

	#endregion

	#region COMPONENT_VARIABLES

	/// <summary>
	/// When true this receiver keeps the Y component of the resulting velocity-delta. Default
	/// false zeroes it — the safety net against sloppy producers, typical for grounded characters
	/// that should be pushed horizontally, not lifted.
	///
	/// Shares its name and polarity with
	/// <see cref="Jmodot.Core.Combat.Reactions.KnockbackResult.PreserveVertical"/> and the
	/// <c>preserveVertical</c> parameter of
	/// <see cref="ApplyKnockback(Vector3, float, Node, bool)"/>: all three are ORed, so either the
	/// receiver or the producer may assert the vertical and neither can veto it.
	/// </summary>
	[ExportGroup("Behavior")]
	[Export] public bool PreserveVertical { get; private set; }

	/// <summary>
	/// Resistance to knockback forces. Resolved via the polymorphic
	/// <see cref="BaseFloatValueDefinition"/> family — assign a <see cref="ConstantFloatDefinition"/>
	/// for flat tuning, or an <see cref="AttributeFloatDefinition"/> to drive from an
	/// <see cref="IStatProvider"/> attribute. Null → 0 (no resistance baseline).
	///
	/// Resistance formula: <c>resistanceFactor = 1 / (1 + stability)</c>
	/// (0 = full force, 1 = half force, 3 = quarter force).
	/// </summary>
	[ExportGroup("Stats")]
	[Export] public BaseFloatValueDefinition? Stability { get; private set; }

	/// <summary>
	/// Mass used to convert incoming impulse (N·s) into a velocity-delta (m/s). Assign a
	/// <see cref="ConstantFloatDefinition"/> for flat tuning or <see cref="AttributeFloatDefinition"/>
	/// for stat-driven mass. Null → 1.0.
	/// </summary>
	[Export] public BaseFloatValueDefinition? Mass { get; private set; }

	/// <summary>Pushes closer together than this are damped by <see cref="RepeatFactor"/>. 0 = never.</summary>
	[ExportGroup("Repeat Hits")]
	[Export(PropertyHint.Range, "0,2,0.05,suffix:s")] public float RepeatWindowSeconds { get; private set; }

	/// <summary>Force multiplier for a push inside the window (first-hit-strong). 1 = no damping; valid range (0, 1].</summary>
	[Export(PropertyHint.Range, "0.05,1,0.05")] public float RepeatFactor { get; private set; } = 1f;

	/// <summary>When true a push also lifts the body a little, in proportion to its horizontal impulse.</summary>
	[ExportGroup("Vertical Pop")]
	[Export] public bool VerticalPop { get; private set; }

	/// <summary>Share of the horizontal velocity-delta added as lift.</summary>
	[Export(PropertyHint.Range, "0,1,0.05")] public float PopFactor { get; private set; } = 0.25f;

	/// <summary>
	/// Cap on the upward speed a lift may give (m/s), whatever the push, the mass or how many pushes land: a body
	/// already rising is only topped up to it.
	/// </summary>
	[Export(PropertyHint.Range, "0,10,0.1,suffix:m/s")] public float PopMaxSpeed { get; private set; } = 1.5f;

	/// <summary>
	/// Only a hit carrying one of these tags lifts the body. Empty = every push lifts. A push that comes with no
	/// hit (a direct <see cref="ApplyKnockback(Vector3, float, Node, bool)"/> call) carries no tags.
	/// </summary>
	[Export] public Godot.Collections.Array<CombatTag> PopTags { get; private set; } = new();

	private KnockbackHoldConfig? _hold;
	/// <summary>Optional victim-only pause before launch. Empty applies pushes immediately without freezing.</summary>
	[Export] public KnockbackHoldConfig? Hold
	{
		get => _hold;
		private set
		{
			if (ResourceExts.SetForwardedSlot(ref _hold, value, HoldForward())) { RefreshHoldWarnings(); }
		}
	}
	/// <summary>True while this receiver owns a pending push and movement suspension.</summary>
	public bool IsHolding { get; private set; }
	/// <summary>
	/// True while this receiver's own push has not landed: held, or queued on the movement processor and not yet
	/// flushed by it. An impulse another system queued, and a sustained push, never make it true.
	/// </summary>
	public bool IsPushPending => IsHolding || (_pushStamped && _movementProcessor.ImpulseFlushCount == _pushStampFlush);
	private bool _pushStamped;
	private ulong _pushStampFlush;
	private float _pushStampedAt;

	/// <summary>
	/// The push-landed evidence a consumer reads. <see cref="Seconds"/> is the combat-time look-back that reaches the
	/// push's own log entry; <see cref="Pending"/> is <see cref="IsPushPending"/>; <see cref="IsOpen"/> stays true for
	/// the one evaluation after the flush that reads the landed push, so branch on it and never on <see cref="Seconds"/>.
	/// </summary>
	public readonly record struct PushEvidence(float Seconds, bool Pending, bool IsOpen);

	private bool EvidenceOpen => IsHolding || (_pushStamped && _movementProcessor.ImpulseFlushCount - _pushStampFlush < 2);

	private PushEvidence Evidence()
	{
		if (!EvidenceOpen) { return default; }
		float elapsed = _combatLog == null ? 0f : _combatLog.CombatTimeElapsed - _pushStampedAt;
		return new PushEvidence(elapsed + 1f / Engine.PhysicsTicksPerSecond, IsPushPending, true);
	}

	private void OpenEvidence()
	{
		if (EvidenceOpen) { return; }
		_pushStampedAt = _combatLog?.CombatTimeElapsed ?? 0f;
	}

	private void ArmFlushStamp()
	{
		OpenEvidence();
		_pushStampFlush = _movementProcessor.ImpulseFlushCount;
		_pushStamped = true;
	}
	private IHealth? _health;
	private IAnimationOrchestrator? _orchestrator;
	private IBlackboard? _blackboard;
	private bool _warnedSuppressionType;
	private HoldState _held = new();

	private struct HoldState
	{
		public Vector3 Impulse;
		public Vector3 Delta;
		public Node? Source;
		public double Deadline;
		public double MaxDeadline;
		public StringName Owner;

		public void Start(Vector3 impulse, Vector3 delta, Node? source, double deadline, double maxDeadline, StringName owner)
		{
			Impulse = impulse;
			Delta = delta;
			Source = source;
			Deadline = deadline;
			MaxDeadline = maxDeadline;
			Owner = owner;
		}

		public void Add(Vector3 impulse, Vector3 delta)
		{
			Impulse += impulse;
			Delta += delta;
		}

		public void Extend(Node? source, double deadline)
		{
			Source = source;
			Deadline = Math.Min(MaxDeadline, Math.Max(Deadline, deadline));
		}

		public void Clear() => Start(Vector3.Zero, Vector3.Zero, null, 0, 0, "");
	}

	private Callable HoldForward() => new(this, MethodName.OnHoldChanged);

	private void OnHoldChanged() => RefreshHoldWarnings();

	private void RefreshHoldWarnings()
	{
		if (Engine.IsEditorHint() && IsInsideTree()) { UpdateConfigurationWarnings(); }
	}

	// Counted in physics ticks: hitstop's time scale leaves the tick count alone, and a hold spans the same ticks at any
	// engine speed, so a fixed-step test engine and the shipped game agree. double.NegativeInfinity makes the first push full.
	private double _lastAppliedAt = double.NegativeInfinity;
	private Func<double> _unscaledSeconds = static () => Engine.GetPhysicsFrames() / (double)Engine.PhysicsTicksPerSecond;

	#endregion

	#region COMPONENT_UPDATES

	public override void _Ready()
	{
		base._Ready();
		SetPhysicsProcess(false);
		if (Engine.IsEditorHint()) { return; }
		// Component disables itself until Initialize() succeeds.
		ProcessMode = ProcessModeEnum.Disabled;
	}

	#endregion

	#region COMPONENT_LOGIC

	/// <summary>
	/// Universal force-carrier filter. Accepts any <see cref="CombatResult"/> implementing
	/// <see cref="IForceCarrier"/> with positive force — currently <see cref="DamageResult"/> and
	/// <see cref="KnockbackResult"/>, plus any future force-bearing result type that adds the marker.
	/// </summary>
	/// <remarks>
	/// <c>PreserveVertical</c> is read off <see cref="KnockbackResult"/> when present and forwarded
	/// to <see cref="ApplyKnockback"/> — producers like <see cref="Jmodot.Implementation.Combat.Effects.KnockbackEffect"/> with
	/// <c>UpwardAngleDegrees</c> &gt; 0 (rising rock pillar) stamp this to signal Direction.Y
	/// is intentional. Other <see cref="IForceCarrier"/> types (DamageResult, future) default
	/// to false and continue to flatten unless <see cref="PreserveVertical"/> is set on the receiver.
	/// </remarks>
	private void OnCombatResult(CombatResult result)
	{
		if (result is not IForceCarrier carrier || carrier.Force <= 0f) { return; }

		var preserveVertical = (result as KnockbackResult)?.PreserveVertical ?? false;
		Apply(carrier.Direction, carrier.Force, result.Source, preserveVertical, result.Sustained, Lifts(result.Tags));
	}

	/// <summary>
	/// Applies a knockback impulse (CharacterBody regime: manual mass-division converts the
	/// incoming N·s impulse into an m/s velocity-delta).
	/// </summary>
	/// <param name="direction">Normalized direction of the knockback.</param>
	/// <param name="incomingForce">Impulse magnitude in N·s.</param>
	/// <param name="attributedSource">Originating cause for HSM transition / VFX / audio chain attribution.</param>
	/// <param name="preserveVertical">
	/// When true, the safety-net flatten is bypassed — the source has stamped Direction.Y as
	/// intentional (e.g., rock pillar's rising-pop). ORed with the receiver's own
	/// <see cref="PreserveVertical"/>: false here still preserves Y if the receiver asks for it.
	/// </param>
	public void ApplyKnockback(Vector3 direction, float incomingForce, Node? attributedSource = null, bool preserveVertical = false)
		=> Apply(direction, incomingForce, attributedSource, preserveVertical, sustained: false, Lifts(null));

	private bool Lifts(IEnumerable<CombatTag>? tags)
		=> PopTags.Count == 0 || (tags != null && tags.Any(PopTags.Contains));

	private void Apply(Vector3 direction, float incomingForce, Node? attributedSource, bool preserveVertical, bool sustained, bool lifts)
	{
		if (!float.IsFinite(incomingForce) || incomingForce <= 0f)
		{
			JmoLogger.Warning(this, $"Knockback skipped: invalid force={incomingForce:F2}.");
			return;
		}
		if (!IsAlive(_movementProcessor))
		{
			JmoLogger.Warning(this, "Knockback skipped: no movement processor. Initialize the receiver first.");
			return;
		}
		if (!IsHolding && _movementProcessor.IsSuspended) { return; }
		var stability = Stability?.ResolveFloatValue(_statProvider) ?? 0f; // 0 = no resistance default
		var mass = Mass?.ResolveFloatValue(_statProvider) ?? 1f;           // 1.0 preserves existing feel
		if (!float.IsFinite(mass) || mass <= 0f)
		{
			JmoLogger.Warning(this, $"Knockback skipped: invalid mass={mass:F2}. Set Mass > 0 in Inspector.");
			return;
		}

		if (!sustained) { _lastAppliedAt = StampBefore(attributedSource, _unscaledSeconds()); }
		var now = _unscaledSeconds();
		var liftRoom = PopMaxSpeed - Mathf.Max(0f, UpwardSpeed());
		var shaping = new KnockbackShaping(
			Damping: sustained ? 1f : KnockbackPolicy.DampingFactor(now - _lastAppliedAt, RepeatWindowSeconds, RepeatFactor),
			PopRatio: VerticalPop && lifts && liftRoom > 0f ? PopFactor : 0f,
			PopMaxImpulse: liftRoom * mass);
		if (!sustained) { _lastAppliedAt = now; }
		var resolved = KnockbackPolicy.Resolve(direction, incomingForce, stability, PreserveVertical || preserveVertical, shaping);
		// CharacterBody regime: input is N·s; manual mass-division to convert to velocity-delta (m/s).
		var velocityDelta = resolved.Impulse / mass;

		var deltaMagnitude = velocityDelta.Length();
		KnockbackPolicy.LogApplied(_combatLog, Entity, ValidSource(attributedSource), resolved.AppliedDirection, deltaMagnitude, sustained);
		if (IsHolding)
		{
			_held.Add(resolved.Impulse, velocityDelta);
			if (!sustained)
			{
				float extension = Hold == null ? 0f : KnockbackHold.Seconds(_held.Impulse.Length(), _held.Delta.Length(), Hold);
				_held.Extend(attributedSource, now + extension);
			}
			return;
		}
		float seconds = Hold == null ? 0f : KnockbackHold.Seconds(resolved.Impulse.Length(), deltaMagnitude, Hold);
		if (!sustained && Hold != null && !IsDead && !IsSuppressed() && float.IsFinite(seconds) && seconds > 0f && double.IsFinite(now)
			&& _movementProcessor.TryClaimSuspension(ClaimKey, SuspensionVelocityPolicy.Zero))
		{
			OpenEvidence();
			_held.Start(resolved.Impulse, velocityDelta, attributedSource, now + seconds, now + Hold.MaxSeconds, ClaimKey);
			IsHolding = true;
			SetPhysicsProcess(true);
			SetSpriteFrozen(true);
			return;
		}

		if (!sustained) { ArmFlushStamp(); }
		QueueImpulse(velocityDelta);
		// A null object is a valid signal argument: the receiver's parameter is Node?.
		EmitSignal(SignalName.KnockbackApplied, resolved.AppliedDirection, deltaMagnitude, ValidSource(attributedSource)!);

		JmoLogger.Debug(this, $"[Impact] Knockback applied: dir={resolved.AppliedDirection}, |Δv|={deltaMagnitude:F2}");
	}

	/// <summary>
	/// Resolves the entity's knockback receiver from <paramref name="bb"/> and reports its push evidence. The one
	/// lookup every push-aware consumer shares.
	/// </summary>
	/// <returns>
	/// <c>default</c> (closed) when no valid receiver is on the blackboard, when the receiver there is of another
	/// kind (2D or rigid body, which keep no evidence), or when no push of its own is live.
	/// </returns>
	public static PushEvidence GetPushEvidence(IBlackboard? bb)
	{
		if (bb == null
			// Every kind of receiver shares the key, and asking the blackboard for this type would log an error on the others.
			|| !bb.TryGet<object>(BBDataSig.KnockbackComponent, out var registered)
			|| registered is not KnockbackComponent3D receiver
			|| !GodotObject.IsInstanceValid(receiver))
		{
			return default;
		}

		return receiver.Evidence();
	}

	private StringName? _claimKey;
	private StringName ClaimKey => _claimKey ??= OwnedSlot.KeyFor(this);

	private static bool IsAlive(object? dependency) => dependency != null
		&& (dependency is not GodotObject godot || GodotObject.IsInstanceValid(godot));
	private bool IsDead => IsAlive(_health) && _health!.IsDead;
	private static Node? ValidSource(Node? source) => IsAlive(source) ? source : null;
	private Node Entity => IsAlive(_combatant) ? _combatant.OwnerNode ?? this : this;

	private readonly Dictionary<Node, double> _tickStamps = new();
	private double _tickAt = double.NaN;

	// Pushes from one source on one tick are one hit, so each damps against the push that preceded the hit.
	private double StampBefore(Node? source, double now)
	{
		if (now != _tickAt)
		{
			_tickStamps.Clear();
			_tickAt = now;
		}
		if (source == null) { return _lastAppliedAt; }
		if (!_tickStamps.TryGetValue(source, out var stamp)) { _tickStamps[source] = stamp = _lastAppliedAt; }
		return stamp;
	}

	private bool IsSuppressed()
	{
		var key = Hold?.SuppressWhileFlagKey;
		if (key == null || key.IsEmpty || !IsAlive(_blackboard)) { return false; }
		if (_blackboard!.TryGet<bool>(key, out var suppressed)) { return suppressed; }
		if (!_warnedSuppressionType && _blackboard.ContainsLocal(key))
		{
			_warnedSuppressionType = true;
			JmoLogger.Warning(this, $"SuppressWhileFlagKey '{key}' is not a bool; suppression reads false.");
		}
		return false;
	}

	private void SetSpriteFrozen(bool frozen)
	{
		if (IsAlive(_orchestrator)) { _orchestrator!.SetFrozen(frozen); }
	}

	public override void _PhysicsProcess(double delta)
	{
		if (Engine.IsEditorHint()) { return; }
		if (!IsHolding) { return; }
		double remaining = _held.Deadline - _unscaledSeconds();
		if (!double.IsFinite(remaining) || !(remaining > 0) || IsSuppressed()) { ReleaseHold(); }
	}

	private void ReleaseHold(bool exiting = false)
	{
		if (!IsHolding) { return; }
		var pending = _held.Delta;
		var source = _held.Source;
		var owner = _held.Owner;
		if (!exiting && IsAlive(_movementProcessor)) { ArmFlushStamp(); }
		IsHolding = false;
		_held.Clear();
		SetPhysicsProcess(false);
		if (IsAlive(_movementProcessor)) { _movementProcessor.ReleaseSuspension(owner); }
		SetSpriteFrozen(false);
		if (exiting)
		{
			Callable.From(() =>
			{
				if (GodotObject.IsInstanceValid(this) && IsInsideTree()) { LaunchPending(pending, source); }
			}).CallDeferred();
			return;
		}
		LaunchPending(pending, source);
	}

	/// <summary>The upward speed the body has or is already about to get.</summary>
	private float UpwardSpeed()
	{
		if (IsHolding) { return _held.Delta.Y; }
		float queued = _movementProcessor.ImpulseFlushCount == _queuedLiftFlush ? _queuedLift : 0f;
		return queued + (IsAlive(_controller) ? _controller!.Velocity.Y : 0f);
	}

	private void QueueImpulse(Vector3 delta)
	{
		if (_movementProcessor.ImpulseFlushCount != _queuedLiftFlush)
		{
			_queuedLift = 0f;
			_queuedLiftFlush = _movementProcessor.ImpulseFlushCount;
		}
		_queuedLift += Mathf.Max(0f, delta.Y);
		_movementProcessor.ApplyImpulse(delta);
	}

	private void LaunchPending(Vector3 pending, Node? source)
	{
		if (!IsAlive(_movementProcessor)) { return; }
		QueueImpulse(pending);
		EmitSignal(SignalName.KnockbackApplied, pending.Normalized(), pending.Length(), ValidSource(source)!); // A null source is passed on.
	}

	private void OnDied(HealthChangeEventArgs args) => ReleaseHold();

	public override void _ExitTree()
	{
		if (Engine.IsEditorHint()) { return; }
		ReleaseHold(exiting: true);
		base._ExitTree();
	}

	#endregion

	#region INTERFACE_IMPLEMENTATION

	public bool IsInitialized { get; private set; }
	public event Action Initialized = delegate { };

	public bool Initialize(IBlackboard bb)
	{
		if (Engine.IsEditorHint()) { return false; }
		_blackboard = bb;
		bb.TryGet(BBDataSig.HealthComponent, out _health);
		bb.TryGet(BBDataSig.AnimationOrchestrator, out _orchestrator);
		if (!bb.TryGet(BBDataSig.MovementProcessor, out _movementProcessor!) || _movementProcessor == null)
		{
			JmoLogger.Error(this, "Required dependency BBDataSig.MovementProcessor not found");
			return false;
		}

		if (!bb.TryGet(BBDataSig.CombatantComponent, out _combatant!) || _combatant == null)
		{
			JmoLogger.Error(this, "Required dependency BBDataSig.CombatantComponent not found");
			return false;
		}

		// Soft dep — null is acceptable. AttributeFloatDefinition.ResolveFloatValue handles null safely.
		bb.TryGet(BBDataSig.Stats, out _statProvider);

		// Soft dep — null is acceptable. Receivers without HSM transition conditions (e.g., barrels,
		// destructibles) won't have a CombatLog attached; the audit-log write becomes a no-op.
		bb.TryGet(BBDataSig.CombatLog, out _combatLog);
		bb.TryGet(BBDataSig.CharacterController, out _controller);

		IsInitialized = true;
		Initialized();
		return true;
	}

	public void OnPostInitialize()
	{
		if (Engine.IsEditorHint()) { return; }
		ProcessMode = ProcessModeEnum.Inherit;
		this.BindWhileInTree<CombatantComponent, Action<CombatResult>>(_combatant, OnCombatResult,
			static (c, h) => c.CombatResultEvent += h, static (c, h) => c.CombatResultEvent -= h);
		if (IsAlive(_health))
		{
			this.BindWhileInTree<IHealth, Action<HealthChangeEventArgs>>(_health!, OnDied,
				static (h, d) => h.OnDied += d, static (h, d) => h.OnDied -= d);
		}
	}

	public Node GetUnderlyingNode() => this;

	/// <summary>Forgets the last push, so the next life's first push is not damped as a repeat.</summary>
	public void OnPoolReset()
	{
		_lastAppliedAt = double.NegativeInfinity;
		_tickAt = double.NaN;
		_tickStamps.Clear();
		_queuedLift = 0f;
	}

	#endregion

	#region CONFIGURATION_WARNINGS

	public override string[] _GetConfigurationWarnings()
		=> ConfigWarnings.SetupFaults(this).Concat(base._GetConfigurationWarnings() ?? []).ToArray();

	#endregion

#if TOOLS
	#region Test Helpers

	// Logic-Domain tests construct the component without going through the BB wiring
	// pipeline (Initialize). These setters allow direct injection so the
	// receiver-side × producer-side PreserveVertical × stat-driven gates can be exercised
	// without a full CombatantComponent + Blackboard fixture. Compiled out of release
	// builds via #if TOOLS.
	internal void SetHealthForTesting(IHealth? value) => _health = value;
	internal void SetBlackboardForTesting(IBlackboard value) => _blackboard = value;
	internal void SetCombatLogForTesting(CombatLog? value) => _combatLog = value;
	internal void SetHoldDeadlineForTest_BypassEvents(double unscaledDeadline) => _held.Deadline = unscaledDeadline;
	internal void SetHoldForTesting(KnockbackHoldConfig? value) => Hold = value;
	internal void SetOrchestratorForTesting(IAnimationOrchestrator? value) => _orchestrator = value;
	internal void SetMovementProcessorForTesting(IMovementProcessor3D processor) =>
		_movementProcessor = processor;
	internal void SetStability(BaseFloatValueDefinition? value) => Stability = value;
	internal void SetMass(BaseFloatValueDefinition? value) => Mass = value;
	internal void SetPreserveVertical(bool value) => PreserveVertical = value;
	internal void SetPopTagsForTesting(params CombatTag[] tags) => PopTags = new(tags);
	internal void SetShapingForTesting(float windowSeconds, float repeatFactor, bool verticalPop, float popFactor, float popMaxSpeed, Func<double> unscaledSeconds)
	{
		RepeatWindowSeconds = windowSeconds;
		RepeatFactor = repeatFactor;
		VerticalPop = verticalPop;
		PopFactor = popFactor;
		PopMaxSpeed = popMaxSpeed;
		_unscaledSeconds = unscaledSeconds;
	}

	#endregion
#endif
}
