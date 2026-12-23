namespace Jmodot.Implementation.Physics;

using System.Collections.Generic;
using Godot;

/// <summary>
/// The one rule for a carrying current (wind, water, a conveyor: a velocity offset). A current moves a body for one
/// step and never becomes the body's own velocity. A surface takes from the body only the body's own push into it:
/// what the body has built up along the surface, or away from it, stays its own while the current holds it there.
/// </summary>
/// <remarks>
/// So a body at rest owns nothing when the current ends, and a walker leaves the surface as soon as it out-runs the
/// current. A body the engine moves by itself adds the current before its step and takes it off here after; a walker
/// moves through <see cref="CarriedSlide"/>.
/// </remarks>
public static class CarryingCurrent
{
    /// <summary>How much of the speed into a surface, in metres per second, must be gone for a contact to have stopped the body.</summary>
    private const float StoppedSpeed = 0.01f;

    /// <summary>The own velocity of a body the engine moves by itself.</summary>
    /// <remarks>
    /// Gravity and friction act inside such a step and are the body's own, so this starts from what the step left.
    /// </remarks>
    /// <param name="moved">The velocity the step left the body with.</param>
    /// <param name="handed">The velocity the step was given: the body's own with the current on top.</param>
    /// <param name="current">The current added for the step.</param>
    /// <param name="contactNormals">Unit normals of the step's contacts, each pointing out of its surface.</param>
    public static Vector3 TakeOff(
        Vector3 moved, Vector3 handed, Vector3 current, IReadOnlyList<Vector3> contactNormals)
    {
        var before = handed - current;
        var own = moved - current;
        for (int i = 0; i < contactNormals.Count; i++)
        {
            var normal = contactNormals[i];
            float into = handed.Dot(normal);
            float left = moved.Dot(normal);
            bool stopped = into < 0f && left > into + StoppedSpeed;
            if (stopped) { own += normal * (Mathf.Max(before.Dot(normal), left) - own.Dot(normal)); }
        }

        return own;
    }

    /// <summary>
    /// The velocity a body struck a surface with: its own, and of the current only the speed square to the surface.
    /// What the current carried along the surface struck nothing.
    /// </summary>
    /// <param name="own">The body's own velocity as it entered the step.</param>
    /// <param name="current">The current added for the step.</param>
    /// <param name="normal">The surface's unit normal, pointing out of it.</param>
    public static Vector3 Strike(Vector3 own, Vector3 current, Vector3 normal)
        => own + (normal * current.Dot(normal));

    /// <summary>
    /// What a body keeps of a <paramref name="rebound"/>: one the current outruns never leaves the surface, so the
    /// body keeps only its speed along it.
    /// </summary>
    public static Vector3 Rebound(Vector3 rebound, Vector3 current, Vector3 normal)
    {
        float away = rebound.Dot(normal);
        return away > 0f && away + current.Dot(normal) <= 0f ? rebound - (normal * away) : rebound;
    }
}
