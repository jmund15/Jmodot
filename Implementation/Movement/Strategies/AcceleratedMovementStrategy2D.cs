namespace Jmodot.Implementation.Movement.Strategies;

using Core.Shared.Attributes;
using Core.Stats;
using Jmodot.Implementation.Shared;

/// <summary>
/// 2D movement strategy using MoveToward toward a max-speed-scaled target with
/// asymmetric acceleration and deceleration stats. Feels snappier than
/// <see cref="LinearMovementStrategy2D"/> for character controllers — accel
/// determines start-up responsiveness, deceleration governs stop responsiveness
/// when input reverses or clears.
///
/// Stat bindings: max_speed, acceleration, deceleration, friction.
///   - acceleration: rate when input direction aligns with current velocity
///   - deceleration: rate when input opposes current velocity
///   - friction: idle rate toward zero
/// With no input the larger of deceleration and friction applies, so a sheet that sets only one of
/// them still stops.
/// </summary>
[GlobalClass, Tool]
public partial class AcceleratedMovementStrategy2D : BaseMovementStrategy2D
{
    /// <summary>The stat that sets top speed.</summary>
    [ExportGroup("Stat Bindings")]
    [Export, RequiredExport] private Attribute _maxSpeedAttr = null!;
    /// <summary>The stat that sets how fast it speeds up, per second.</summary>
    [Export, RequiredExport] private Attribute _accelerationAttr = null!;
    /// <summary>The stat used instead of acceleration while the input points against the current motion, per second. Bigger turns around quicker.</summary>
    [Export, RequiredExport] private Attribute _decelerationAttr = null!;
    /// <summary>The stat that sets how fast it stops with no input, per second. Bigger stops sooner.</summary>
    [Export, RequiredExport] private Attribute _frictionAttr = null!;

    public override Vector2 CalculateVelocity(Vector2 currentVelocity, Vector2 desiredDirection,
        Vector2 previousDirection, IStatProvider stats, float delta)
    {
        var maxSpeed = stats.GetStatValue<float>(_maxSpeedAttr);
        var accel = stats.GetStatValue<float>(_accelerationAttr);
        var decel = stats.GetStatValue<float>(_decelerationAttr);
        var friction = stats.GetStatValue<float>(_frictionAttr);

        if (desiredDirection.IsZeroApprox())
        {
            return currentVelocity.MoveToward(Vector2.Zero,
                Mathf.Max(JmoMath.RateStep(decel, delta), JmoMath.RateStep(friction, delta)));
        }

        var targetVelocity = desiredDirection * maxSpeed;

        // Asymmetric rate: if current velocity's direction opposes desiredDirection
        // (dot product negative), use the deceleration rate for snappier turn-arounds.
        // Otherwise use acceleration. This produces responsive character control.
        var rate = (currentVelocity.Dot(desiredDirection) < 0f) ? decel : accel;

        return currentVelocity.MoveToward(targetVelocity, JmoMath.RateStep(rate, delta));
    }

    #region Test Helpers
#if TOOLS
    internal void SetMaxSpeedAttrForTest(Attribute attr) => _maxSpeedAttr = attr;
    internal void SetAccelerationAttrForTest(Attribute attr) => _accelerationAttr = attr;
    internal void SetDecelerationAttrForTest(Attribute attr) => _decelerationAttr = attr;
    internal void SetFrictionAttrForTest(Attribute attr) => _frictionAttr = attr;
#endif
    #endregion
}
