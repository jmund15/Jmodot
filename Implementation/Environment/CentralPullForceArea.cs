namespace Jmodot.Implementation.Environment;

using Godot;
using Core.Combat;
using Core.Environment;

/// <summary>
/// A force provider that pulls targets toward the area's center: escape resistance, gravity wells, tractor beams.
/// With no fade it pulls equally hard from everywhere inside the area. <see cref="SetFade"/> gives it a middle that
/// holds at full strength and an edge a target can walk out of.
/// </summary>
[GlobalClass]
public partial class CentralPullForceArea : Area3D, IForceProvider3D
{
    private float _pullStrength = 0f;
    private float _core = 0f;
    private float _reach = 0f;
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
    /// Makes the pull a well on the ground. Its hold is full within <paramref name="core"/> metres of the middle and
    /// falls in a straight line to nothing at <paramref name="reach"/>. It pushes along the ground only. Inside the core
    /// the push eases to nothing at the middle, so what it holds comes to rest there instead of shaking; outside, the
    /// push fades faster than the hold, so loose things lying beside a passing well stay where they are.
    /// </summary>
    public void SetFade(float core, float reach)
    {
        _core = core;
        _reach = reach;
    }

    /// <inheritdoc />
    public float GetHoldFor(Node3D target)
    {
        if (target == null || !(_pullStrength > 0f) || _exceptions?.Excepts(target) == true) { return 0f; }
        return _pullStrength * FadeAt(ToCenter(target).Length());
    }

    private bool Fades => _reach > 0f;

    private Vector3 ToCenter(Node3D target)
    {
        var toCenter = GlobalPosition - target.GlobalPosition;
        return Fades ? toCenter with { Y = 0f } : toCenter;
    }

    private float FadeAt(float distance)
    {
        if (!Fades || distance <= _core) { return 1f; }
        return distance < _reach ? (_reach - distance) / (_reach - _core) : 0f;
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
        float hold = GetHoldFor(target);
        if (hold <= 0f) { return Vector3.Zero; }

        var toCenter = ToCenter(target);
        float distance = toCenter.Length();
        if (distance < 0.0001f) { return Vector3.Zero; }

        float ease = distance < _core ? distance / _core : FadeAt(distance);
        return toCenter * (hold * ease / distance);
    }
}
