using Godot;
using System;
using Jmodot.Core.Components;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Actors;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Reactions;
using Jmodot.Implementation.Actors;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Shared;

namespace Jmodot.Implementation.Combat;

/// <summary>
/// 2D twin of <see cref="KnockbackComponent3D"/>. Handles knockback application
/// for CharacterBody2D entities. Subscribes to CombatantComponent.CombatResultEvent
/// and applies impulses immediately via MovementProcessor2D when DamageResult
/// contains force.
///
/// REQUIRED BLACKBOARD DEPENDENCIES:
/// - BBDataSig.MovementProcessor (IMovementProcessor2D) — applies the impulse
/// - BBDataSig.CombatantComponent (CombatantComponent) — source of combat events
///
/// Note: the 3D variant's FlattenKnockback export is omitted — top-down 2D has
/// no "up axis" to flatten against. 2D consumers that want cardinal-axis
/// clamping should do it in their own layer.
///
/// Registers on the shared BBDataSig.KnockbackComponent key.
/// </summary>
[GlobalClass]
public partial class KnockbackComponent2D : Node2D, IComponent, IBlackboardProvider, IKnockbackReceiver2D
{
    #region IBlackboardProvider Implementation
    public (StringName Key, object Value)? Provision => (BBDataSig.KnockbackComponent, this);
    #endregion

    #region SIGNALS

    /// <summary>
    /// Emitted when knockback is applied. Useful for VFX, audio, or other reactive systems.
    /// </summary>
    [Signal] public delegate void KnockbackAppliedEventHandler(Vector2 direction, float force);

    #endregion

    #region DEPENDENCIES

    private IMovementProcessor2D _movementProcessor = null!;
    private CombatantComponent _combatant = null!;

    #endregion

    #region COMPONENT_VARIABLES

    /// <summary>
    /// Resistance to knockback forces. Uses diminishing returns formula:
    /// resistanceFactor = 1 / (1 + stability).
    /// 0 = no resistance (full knockback), 1 = half force, 3 = quarter force.
    /// </summary>
    [Export(PropertyHint.Range, "0,20,0.1")] public float Stability { get; set; }

    /// <summary>Add: the push goes on top of the body's own speed. Replace: the body drops its own speed and moves only with the push.</summary>
    [Export] public ImpulseMode Mode { get; set; } = ImpulseMode.Add;

    /// <summary>
    /// The hardest one push may be, once it has been scaled: a stronger one lands at this. Keeps a state that raises
    /// <see cref="ForceScale"/> from throwing the body absurdly fast. 0 sets no limit.
    /// </summary>
    [Export(PropertyHint.Range, "0,20000,100,or_greater,suffix:px/s")] public float MostForce { get; set; }

    /// <summary>
    /// Scales every push, after <see cref="Stability"/>. For a state that changes how hard hits land while it
    /// runs: set it on entry and put 1 back on exit. 0 ignores the push.
    /// </summary>
    public float ForceScale { get; set; } = 1f;

    #endregion

    #region COMPONENT_UPDATES

    public override void _Ready()
    {
        base._Ready();
        ProcessMode = ProcessModeEnum.Disabled;
    }

    #endregion

    #region COMPONENT_LOGIC

    private void OnCombatResult(CombatResult result)
    {
        if (result is DamageResult damageResult && damageResult.Force > 0)
        {
            // DamageResult.Direction is Vector3; 2D flattens via XZ→XY projection
            // (HurtboxComponent2D adapts with the same convention).
            var direction2D = new Vector2(damageResult.Direction.X, damageResult.Direction.Z);
            ApplyKnockback(direction2D, damageResult.Force);
        }
    }

    /// <summary>
    /// Applies a knockback impulse to the MovementProcessor2D.
    /// </summary>
    /// <param name="direction">The normalized direction of the knockback.</param>
    /// <param name="force">The magnitude of the knockback force.</param>
    public void ApplyKnockback(Vector2 direction, float force)
    {
        if (_movementProcessor == null)
        {
            JmoLogger.Warning(this, "Knockback skipped: no movement processor. Initialize the receiver first.");
            return;
        }

        if (!float.IsFinite(force) || force <= 0f)
        {
            JmoLogger.Warning(this, $"Knockback skipped: invalid force={force:F2}.");
            return;
        }

        var scaledForce = force * StabilityScaling.CalculateResistanceFactor(Stability) * ForceScale;
        if (MostForce > 0f) { scaledForce = Mathf.Min(scaledForce, MostForce); }
        // No push at all, so that Replace does not stop a body that ignores the hit.
        if (!(scaledForce > 0f)) { return; }

        _movementProcessor.ApplyImpulse(direction * scaledForce, Mode);
        EmitSignal(SignalName.KnockbackApplied, direction, scaledForce);
    }

    #endregion

    #region INTERFACE_IMPLEMENTATION

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    public bool Initialize(IBlackboard bb)
    {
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

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        ProcessMode = ProcessModeEnum.Inherit;
        this.BindWhileInTree<CombatantComponent, Action<CombatResult>>(_combatant, OnCombatResult,
            static (s, h) => s.CombatResultEvent += h, static (s, h) => s.CombatResultEvent -= h);
    }

    public Node GetUnderlyingNode() => this;

    #endregion
}
