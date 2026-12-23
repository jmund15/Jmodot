namespace Jmodot.Implementation.Physics;

using System.Collections.Generic;
using Godot;

/// <summary>
/// The one rule for a carrying current (wind, water, a conveyor: a velocity offset). It moves a body for one step and
/// must never stay in the body's own velocity. A host adds the current before its step and takes it off here after.
/// </summary>
/// <remarks>
/// A surface that blocks the body takes the current's speed into it as well as the body's. Taking the whole current
/// off anyway leaves the body with the current's speed reversed, and launches it off the surface when the current ends.
/// </remarks>
public static class CarryingCurrent
{
    /// <summary>How much of the speed into a surface, in metres (2D: pixels) per second, must be gone for it to have blocked the body.</summary>
    private const float BlockedSpeed = 0.01f;

    /// <summary>The margin the engine adds to a walker's floor angle when it tells a floor from a wall, in radians.</summary>
    private const float FloorAngleMargin = 0.01f;

    /// <summary>
    /// The own velocity of a body the engine moves by itself: <paramref name="moved"/> less what is left of
    /// <paramref name="current"/> after each surface that blocked it.
    /// </summary>
    /// <remarks>
    /// Blocking is read from the contacts, not from lost speed: gravity also changes the speed of such a body during
    /// its step, and no surface did that.
    /// </remarks>
    /// <param name="moved">The velocity the step left the body with.</param>
    /// <param name="handed">The velocity the step was given: the body's own with the current on top.</param>
    /// <param name="current">The current added for the step.</param>
    /// <param name="contactNormals">Unit normals of the step's contacts, each pointing out of its surface.</param>
    public static Vector3 TakeOff(
        Vector3 moved, Vector3 handed, Vector3 current, IReadOnlyList<Vector3> contactNormals)
    {
        var left = current;
        for (int i = 0; i < contactNormals.Count; i++) { left = LeaveAt(contactNormals[i], moved, handed, left); }

        return moved - left;
    }

    /// <summary>The own velocity of a body that has just run <c>MoveAndSlide</c>, by the way that call answers a contact.</summary>
    /// <param name="body">The body, still holding the slide collisions of the step.</param>
    /// <param name="moved">The velocity the step left the body with.</param>
    /// <param name="handed">The velocity the step was given: the body's own with the current on top.</param>
    /// <param name="current">The current added for the step.</param>
    public static Vector3 TakeOff(CharacterBody3D body, Vector3 moved, Vector3 handed, Vector3 current)
    {
        int slides = body.GetSlideCollisionCount();
        if (slides == 0 || current == Vector3.Zero) { return moved - current; }

        bool walks = body.MotionMode == CharacterBody3D.MotionModeEnum.Grounded;
        var left = current;
        for (int i = 0; i < slides; i++)
        {
            var slide = body.GetSlideCollision(i);
            for (int j = 0; j < slide.GetCollisionCount(); j++)
            {
                var normal = slide.GetNormal(j);
                // On a floor of any slope the engine cuts a walker's velocity along its up direction, not along the floor.
                if (walks && normal.AngleTo(body.UpDirection) <= body.FloorMaxAngle + FloorAngleMargin) { normal = body.UpDirection; }
                left = LeaveAt(normal, moved, handed, left);
            }
        }

        // A wall met nearly head on stops a walker whole, its speed along the wall included.
        float speed = left.Length();
        if (speed > BlockedSpeed)
        {
            var along = left / speed;
            left -= along * Mathf.Clamp((handed - moved).Dot(along), 0f, speed);
        }

        return moved - left;
    }

    /// <inheritdoc cref="TakeOff(CharacterBody3D, Vector3, Vector3, Vector3)"/>
    public static Vector2 TakeOff(CharacterBody2D body, Vector2 moved, Vector2 handed, Vector2 current)
    {
        int slides = body.GetSlideCollisionCount();
        if (slides == 0 || current == Vector2.Zero) { return moved - current; }

        bool walks = body.MotionMode == CharacterBody2D.MotionModeEnum.Grounded;
        var left = current;
        for (int i = 0; i < slides; i++)
        {
            var normal = body.GetSlideCollision(i).GetNormal();
            if (walks && Mathf.Abs(normal.AngleTo(body.UpDirection)) <= body.FloorMaxAngle + FloorAngleMargin) { normal = body.UpDirection; }
            float into = handed.Dot(normal);
            if (into < 0f && moved.Dot(normal) > into + BlockedSpeed) { left -= normal * left.Dot(normal); }
        }

        float speed = left.Length();
        if (speed > BlockedSpeed)
        {
            var along = left / speed;
            left -= along * Mathf.Clamp((handed - moved).Dot(along), 0f, speed);
        }

        return moved - left;
    }

    /// <summary>What <paramref name="current"/> has left after a contact: all of it, or none of the part into a surface that blocked the body.</summary>
    private static Vector3 LeaveAt(Vector3 normal, Vector3 moved, Vector3 handed, Vector3 current)
    {
        float into = handed.Dot(normal);
        bool blocked = into < 0f && moved.Dot(normal) > into + BlockedSpeed;
        return blocked ? current - (normal * current.Dot(normal)) : current;
    }
}
