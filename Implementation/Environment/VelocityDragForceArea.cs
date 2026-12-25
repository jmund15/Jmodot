namespace Jmodot.Implementation.Environment;

using Godot;
using Core.Environment;
using Core.Movement;
using Jmodot.Implementation.Shared;

/// <summary>
/// A force provider that applies drag force to match target velocity to source velocity.
/// Used for currents, conveyors, and other effects that carry entities along.
/// Force = (sourceVelocity - targetVelocity) * dragRatio
/// </summary>
[GlobalClass]
public partial class VelocityDragForceArea : Area3D, IForceProvider3D
{
    private IVelocityProvider3D? _velocitySource;
    private float _dragRatio = 1.0f;

    /// <inheritdoc />
    public bool IsCaptureForce => true;

    /// <summary>
    /// Initialize the velocity drag force area.
    /// </summary>
    /// <param name="velocitySource">The source providing velocity to match.</param>
    /// <param name="dragRatio">Multiplier on velocity difference (1.0 = full match). A negative or
    /// non-numeric ratio drags nothing.</param>
    public void Initialize(IVelocityProvider3D velocitySource, float dragRatio)
    {
        _velocitySource = velocitySource;
        _dragRatio = float.IsFinite(dragRatio) && dragRatio > 0f ? dragRatio : 0f;
    }

    /// <summary>
    /// Returns the drag force to apply to a target.
    /// Pulls target velocity toward source velocity.
    /// </summary>
    public Vector3 GetForceFor(Node3D target)
    {
        if (_velocitySource == null || (_velocitySource is GodotObject source && !IsInstanceValid(source)))
        {
            return Vector3.Zero;
        }

        var sourceVel = _velocitySource.LinearVelocity;
        var targetVel = target?.ResolveLinearVelocity() ?? Vector3.Zero;

        return (sourceVel - targetVel) * _dragRatio;
    }
}
