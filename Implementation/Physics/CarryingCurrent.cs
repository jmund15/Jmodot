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
/// current. A host adds the current before its step and takes it off here after.
/// </remarks>
public static class CarryingCurrent
{
    /// <summary>How much of the speed into a surface, in metres per second, must be gone for a contact to have stopped the body.</summary>
    private const float StoppedSpeed = 0.01f;

    /// <summary>The margin the engine adds to a walker's floor angle when it tells a floor or a ceiling from a wall, in radians.</summary>
    private const float FloorAngleMargin = 0.01f;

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

    /// <summary>The own velocity of a body that has just run <c>MoveAndSlide</c>.</summary>
    /// <remarks>
    /// The engine can stop a walker whole at a wall, its speed along the wall included, so in contact this starts from
    /// what the body brought to the step, never from what the step left.
    /// </remarks>
    /// <param name="body">The body, still holding the slide collisions of the step.</param>
    /// <param name="moved">The velocity the step left the body with.</param>
    /// <param name="handed">The velocity the step was given: the body's own with the current on top.</param>
    /// <param name="current">The current added for the step.</param>
    public static Vector3 TakeOff(CharacterBody3D body, Vector3 moved, Vector3 handed, Vector3 current)
    {
        if (current == Vector3.Zero) { return moved; }

        bool walks = body.MotionMode == CharacterBody3D.MotionModeEnum.Grounded;
        // The engine can stand a walker on a floor without reporting a contact, so the floor is read from the body.
        bool stands = walks && body.IsOnFloor();
        int slides = body.GetSlideCollisionCount();
        if (slides == 0 && !stands) { return moved - current; }

        // As in the engine, a floor of any slope cuts a walker's velocity along its up direction and a wall of any
        // slant cuts it level. Cutting along the slanted normal would turn a push into the wall into a climb.
        var own = handed - current;
        if (stands) { own = WithoutPush(own, handed, body.UpDirection); }
        for (int i = 0; i < slides; i++)
        {
            var slide = body.GetSlideCollision(i);
            for (int j = 0; j < slide.GetCollisionCount(); j++)
            {
                var normal = slide.GetNormal(j);
                if (walks)
                {
                    float fromUp = normal.AngleTo(body.UpDirection);
                    if (fromUp <= body.FloorMaxAngle + FloorAngleMargin) { continue; }
                    bool isCeiling = Mathf.Pi - fromUp <= body.FloorMaxAngle + FloorAngleMargin;
                    if (!isCeiling) { normal = normal.Slide(body.UpDirection).Normalized(); }
                }

                own = WithoutPush(own, handed, normal);
            }
        }

        return own;
    }

    /// <inheritdoc cref="TakeOff(CharacterBody3D, Vector3, Vector3, Vector3)"/>
    public static Vector2 TakeOff(CharacterBody2D body, Vector2 moved, Vector2 handed, Vector2 current)
    {
        if (current == Vector2.Zero) { return moved; }

        bool walks = body.MotionMode == CharacterBody2D.MotionModeEnum.Grounded;
        bool stands = walks && body.IsOnFloor();
        int slides = body.GetSlideCollisionCount();
        if (slides == 0 && !stands) { return moved - current; }

        var own = handed - current;
        if (stands) { own = WithoutPush(own, handed, body.UpDirection); }
        for (int i = 0; i < slides; i++)
        {
            var normal = body.GetSlideCollision(i).GetNormal();
            if (walks)
            {
                float fromUp = Mathf.Abs(normal.AngleTo(body.UpDirection));
                if (fromUp <= body.FloorMaxAngle + FloorAngleMargin) { continue; }
                bool isCeiling = Mathf.Pi - fromUp <= body.FloorMaxAngle + FloorAngleMargin;
                if (!isCeiling) { normal = normal.Slide(body.UpDirection).Normalized(); }
            }

            own = WithoutPush(own, handed, normal);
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

    /// <summary>What a body owns after a surface answered the step: its own velocity less its own push into the surface.</summary>
    private static Vector3 WithoutPush(Vector3 own, Vector3 handed, Vector3 normal)
        => handed.Dot(normal) < 0f ? own - (normal * Mathf.Min(own.Dot(normal), 0f)) : own;

    private static Vector2 WithoutPush(Vector2 own, Vector2 handed, Vector2 normal)
        => handed.Dot(normal) < 0f ? own - (normal * Mathf.Min(own.Dot(normal), 0f)) : own;
}
