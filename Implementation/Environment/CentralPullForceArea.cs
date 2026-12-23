namespace Jmodot.Implementation.Environment;

using Godot;
using Core.Combat;
using Core.Environment;

/// <summary>
/// A force provider that pulls targets toward the area's center.
/// Used for escape resistance, gravity wells, and tractor beams.
/// Force = directionToCenter * pullStrength
/// </summary>
[GlobalClass]
public partial class CentralPullForceArea : Area3D, IForceProvider3D
{
    private float _pullStrength = 0f;
    private ICombatExceptionProvider? _exceptions;

    /// <inheritdoc />
    public bool IsCaptureForce => true;

    /// <summary>
    /// Initialize the central pull force area.
    /// </summary>
    /// <param name="pullStrength">Flat force magnitude toward center.</param>
    /// <param name="exceptions">Whom the area never pulls, asked on every read; null pulls everyone.</param>
    public void Initialize(float pullStrength, ICombatExceptionProvider? exceptions = null)
    {
        _pullStrength = pullStrength;
        _exceptions = exceptions;
    }

    /// <summary>
    /// Update pull strength at runtime (e.g., tier-based scaling).
    /// </summary>
    public void SetStrength(float pullStrength)
    {
        _pullStrength = pullStrength;
    }

    /// <summary>
    /// Returns the pull force toward the area's center.
    /// </summary>
    public Vector3 GetForceFor(Node3D target)
    {
        if (target == null || _pullStrength <= 0 || _exceptions?.Excepts(target) == true)
        {
            return Vector3.Zero;
        }

        var centerPos = GlobalPosition;
        var targetPos = target.GlobalPosition;
        var toCenter = centerPos - targetPos;

        // Handle edge case: target at center
        if (toCenter.LengthSquared() < 0.0001f)
        {
            return Vector3.Zero;
        }

        var dirToCenter = toCenter.Normalized();
        return dirToCenter * _pullStrength;
    }
}
