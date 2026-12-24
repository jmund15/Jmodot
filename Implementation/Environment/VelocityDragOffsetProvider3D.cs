namespace Jmodot.Implementation.Environment;

using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Environment;
using Jmodot.Core.Movement;
using Jmodot.Implementation.Shared;

/// <summary>
/// Provides a velocity offset that drags targets toward source velocity.
/// Friction-independent: all entities are carried at the same rate regardless of their friction.
/// DragRatio is intuitive: 1.0 = match source speed exactly, 0.5 = half source speed.
/// It never carries a body past the source: what the body already does along the way counts.
/// </summary>
[GlobalClass]
public partial class VelocityDragOffsetProvider3D : Area3D, IVelocityOffsetProvider3D
{
    private IVelocityProvider3D? _velocitySource;
    private float _dragRatio = 1.0f;
    private ICombatExceptionProvider? _exceptions;

    /// <inheritdoc />
    public bool IsCaptureOffset => true;

    /// <summary>Starts dragging what the area overlaps toward the velocity of <paramref name="velocitySource"/>.</summary>
    /// <param name="velocitySource">What the dragged targets follow.</param>
    /// <param name="dragRatio">How much of that velocity they take on, 0 to 1.</param>
    /// <param name="exceptions">Whom the area never drags, asked on every read; null drags everyone.</param>
    public void Initialize(IVelocityProvider3D velocitySource, float dragRatio, ICombatExceptionProvider? exceptions = null)
    {
        _velocitySource = velocitySource;
        _exceptions = exceptions;
        _dragRatio = Mathf.Clamp(dragRatio, 0f, 1f);
    }

    /// <summary>
    /// Update drag ratio at runtime (e.g., tier-based scaling).
    /// </summary>
    public void SetDragRatio(float dragRatio)
    {
        _dragRatio = Mathf.Clamp(dragRatio, 0f, 1f);
    }

    public Vector3 GetVelocityOffsetFor(Node3D target)
    {
        if (_velocitySource == null || _exceptions?.Excepts(target) == true)
        {
            return Vector3.Zero;
        }

        var velocity = _velocitySource.LinearVelocity;
        float speed = velocity.Length();
        if (!(speed > 0f)) { return Vector3.Zero; }

        var along = velocity / speed;
        float own = target.ResolveLinearVelocity().Dot(along);
        return along * Mathf.Clamp(speed - own, 0f, speed * _dragRatio);
    }
}
