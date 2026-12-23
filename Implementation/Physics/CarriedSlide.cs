namespace Jmodot.Implementation.Physics;

using System;
using Godot;

/// <summary>
/// <c>MoveAndSlide</c> with a carrying current on top for one step. The body's own velocity gets the answer the engine
/// would give it in still air, on every surface the step met, and nothing of the current.
/// </summary>
/// <remarks>
/// The engine answers one velocity, the body's own with the current on top, so its answer cannot be split afterwards.
/// This gives the body's own velocity the same branches the engine takes (<c>CharacterBody3D::_move_and_slide_grounded</c>
/// and its 2D twin, Godot 4.8), and only where both the step and the body itself push into the surface: what the body
/// has built up along a surface, or away from it, stays its own while the current holds it there. A contact can hold two
/// walls and does not tell which one the engine answered, so each of them answers in turn. A ceiling that moves down on
/// the body is the one branch left out.
/// </remarks>
public static class CarriedSlide
{
    /// <summary>The margin the engine adds to a walker's floor angle when it tells a floor or a ceiling from a wall, in radians.</summary>
    private const float FloorAngleMargin = 0.01f;

    /// <summary>The slowest push into a surface that counts as one, so rounding never turns a glide along a wall into a push.</summary>
    private const float SlowestPush = 0.001f;

    /// <summary>The share of a speed that counts as a push. The engine's normals are off by a few ten-thousandths, which a fast body would feel.</summary>
    private const float GrazingShare = 0.002f;

    /// <summary>The most contacts <c>CharacterBody3D</c> asks for in one collision.</summary>
    private const int MostContacts = 6;

    /// <summary>
    /// Moves <paramref name="body"/> by its velocity with <paramref name="current"/> on top and leaves it its own
    /// velocity. Returns how fast the current carries the body: the whole current in the open, nothing of it into a
    /// fixed surface. A loose body in the way takes nothing off, because the same current may carry that one too.
    /// </summary>
    public static Vector3 Move(CharacterBody3D body, Vector3 current)
    {
        if (current == Vector3.Zero)
        {
            body.MoveAndSlide();
            return Vector3.Zero;
        }

        var own = body.Velocity;
        bool wasOnFloor = body.IsOnFloor();
        body.Velocity = own + current;
        body.MoveAndSlide();
        var moved = body.Velocity;
        // A floating body gets no answer at all: the engine slides its path and leaves its velocity alone.
        bool answered = body.MotionMode == CharacterBody3D.MotionModeEnum.Grounded
            && (body.GetSlideCollisionCount() > 0 || body.IsOnFloor());
        body.Velocity = answered ? Answer(body, own, own + current, moved, wasOnFloor) : moved - current;
        return LessWhatIsHeld(body, current);
    }

    private static Vector3 LessWhatIsHeld(CharacterBody3D body, Vector3 current)
    {
        if (body.IsOnFloor() && Pushes(current, body.GetFloorNormal())) { current = current.Slide(body.GetFloorNormal()); }

        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var slide = body.GetSlideCollision(i);
            var normal = slide.GetNormal();
            if (!Pushes(current, normal)) { continue; }

            bool isFixed = PhysicsServer3D.BodyGetMode(slide.GetColliderRid()) == PhysicsServer3D.BodyMode.Static;
            if (isFixed) { current = current.Slide(normal); }
        }

        return current;
    }

    /// <summary>
    /// Moves <paramref name="body"/> by its velocity with <paramref name="current"/> on top and leaves it its own velocity.
    /// </summary>
    public static void Move(CharacterBody2D body, Vector2 current)
    {
        if (current == Vector2.Zero)
        {
            body.MoveAndSlide();
            return;
        }

        var own = body.Velocity;
        bool wasOnFloor = body.IsOnFloor();
        body.Velocity = own + current;
        body.MoveAndSlide();
        bool answered = body.MotionMode == CharacterBody2D.MotionModeEnum.Grounded
            && (body.GetSlideCollisionCount() > 0 || body.IsOnFloor());
        body.Velocity = answered ? Answer(body, own, own + current, wasOnFloor) : body.Velocity - current;
    }

    /// <summary>Gives <paramref name="own"/> the answer of every surface the step met and did not leave again, in the order it met them.</summary>
    private static Vector3 Answer(CharacterBody3D body, Vector3 own, Vector3 handed, Vector3 moved, bool wasOnFloor)
    {
        var up = body.UpDirection;
        var start = own;
        // The engine can stand a walker on a floor without reporting a contact, so the floor is read from the body.
        // Only a walker is snapped to a floor: a body in the air that moves off a slope would have missed this one.
        bool lands = own.Dot(up) <= 0f && (wasOnFloor || own.Dot(body.GetFloorNormal()) < 0f);
        if (lands && body.IsOnFloor() && handed.Dot(up) <= 0f) { own = own.Slide(up); }

        bool metWall = false;
        Span<Vector3> walls = stackalloc Vector3[MostContacts];
        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var slide = body.GetSlideCollision(i);
            int wallCount = SortWalls(body, slide, walls, out bool hasCeiling);
            bool answered = false;
            foreach (var wall in walls[..wallCount])
            {
                // A wall the body only touches while the step leads away from it answers nothing.
                if (!Pushes(handed, wall) && Pushes(-moved.Slide(up), wall)) { continue; }

                var left = MeetWall(body, wall, own, start, wasOnFloor, metWall);
                if (left == own) { continue; }

                own = left;
                answered = metWall = true;
            }

            if (hasCeiling && !answered && Pushes(handed, slide.GetNormal())) { own = MeetCeiling(body, slide.GetNormal(), own, start); }
        }

        return own;
    }

    /// <summary>
    /// What a wall leaves of a velocity that began the step as <paramref name="start"/>.
    /// <paramref name="metWall"/>: another wall answered it earlier in the step.
    /// </summary>
    private static Vector3 MeetWall(
        CharacterBody3D body, Vector3 wall, Vector3 velocity, Vector3 start, bool wasOnFloor, bool metWall)
    {
        var up = body.UpDirection;
        var facing = wall.Slide(up).Normalized();
        var level = start.Slide(up);
        bool rises = start.Dot(up) > 0f;
        // Under an overhang a rising body still pushes into the wall after the first contact turned its level part away.
        if (!Pushes(velocity, wall) || !(Pushes(velocity, facing) || (rises && Pushes(level, facing)))) { return velocity; }

        var vertical = up * velocity.Dot(up);
        bool cornered = body.FloorBlockOnWall && metWall && !rises && (body.IsOnFloor() || velocity.Dot(up) >= 0f);
        if (cornered) { return vertical; }
        // The engine turns the path of a body that set out away from the wall, and leaves its velocity.
        if (Pushes(-level, facing)) { return velocity; }
        if (wasOnFloor && level.AngleTo(-facing) < body.WallMinSlideAngle) { return vertical; }
        if (!body.FloorBlockOnWall) { return velocity; }

        return rises ? vertical + velocity.Slide(wall).Slide(up) : velocity.Slide(facing);
    }

    private static Vector3 MeetCeiling(CharacterBody3D body, Vector3 normal, Vector3 velocity, Vector3 start)
    {
        if (!Pushes(velocity, normal)) { return velocity; }

        var up = body.UpDirection;
        bool rises = start.Dot(up) > 0f;
        if (body.SlideOnCeiling) { return rises ? velocity.Slide(normal) : up * velocity.Dot(up); }

        return rises ? velocity.Slide(up) : velocity;
    }

    private static bool Pushes(Vector3 velocity, Vector3 normal)
        => velocity.Dot(normal) < -Mathf.Max(SlowestPush, velocity.Length() * GrazingShare);

    /// <summary>
    /// Fills <paramref name="walls"/> with the walls one collision holds, deepest first as the engine lists them, and
    /// returns how many. Walls that together carry the body are a floor.
    /// </summary>
    private static int SortWalls(CharacterBody3D body, KinematicCollision3D slide, Span<Vector3> walls, out bool hasCeiling)
    {
        var up = body.UpDirection;
        float floorAngle = body.FloorMaxAngle + FloorAngleMargin;
        int count = 0;
        bool hasFloor = false;
        hasCeiling = false;
        for (int i = 0; i < slide.GetCollisionCount(); i++)
        {
            var normal = slide.GetNormal(i);
            float fromUp = normal.AngleTo(up);
            if (fromUp <= floorAngle) { hasFloor = true; }
            else if (Mathf.Pi - fromUp <= floorAngle) { hasCeiling = true; }
            else if (count < walls.Length && !Holds(walls[..count], normal)) { walls[count++] = normal; }
        }

        if (count > 1 && !hasFloor)
        {
            var sum = Vector3.Zero;
            foreach (var wall in walls[..count]) { sum += wall; }
            if (sum.Normalized().AngleTo(up) <= floorAngle) { return 0; }
        }

        return count;
    }

    private static bool Holds(ReadOnlySpan<Vector3> walls, Vector3 normal)
    {
        foreach (var wall in walls)
        {
            if (wall.IsEqualApprox(normal)) { return true; }
        }

        return false;
    }

    private static Vector2 Answer(CharacterBody2D body, Vector2 own, Vector2 handed, bool wasOnFloor)
    {
        var up = body.UpDirection;
        var level = own.Slide(up);
        var handedLevel = handed.Slide(up);
        bool rises = own.Dot(up) > 0f;
        bool stands = body.IsOnFloor();
        float floorAngle = body.FloorMaxAngle + FloorAngleMargin;

        bool metFloor = false, metWall = false, metCeiling = false;
        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var slide = body.GetSlideCollision(i);
            var normal = slide.GetNormal();
            float fromUp = Mathf.Abs(normal.AngleTo(up));
            if (fromUp <= floorAngle) { metFloor = true; }
            else if (Mathf.Pi - fromUp <= floorAngle) { metCeiling = true; }
            else { metWall = true; }

            if (slide.GetRemainder().IsZeroApprox()) { break; }
            if (own.Dot(normal) >= -SlowestPush || handed.Dot(normal) >= 0f) { continue; }

            if (body.FloorBlockOnWall && metWall && handedLevel.Dot(normal) <= 0f)
            {
                // A walker that steps off its floor into a wall is stopped whole.
                if (wasOnFloor && !metFloor && !rises && level.Dot(normal) < -SlowestPush) { return Vector2.Zero; }
            }
            else if (metCeiling)
            {
                if (body.SlideOnCeiling) { own = rises ? own.Slide(normal) : up * own.Dot(up); }
                else if (rises) { own = own.Slide(up); }
            }
        }

        if (body.IsOnWallOnly() && body.GetSlideCollisionCount() > 0)
        {
            // In the air a wall leaves the level part of the slide along its slant, and never turns it round.
            var normal = body.GetSlideCollision(0).GetNormal();
            if (own.Dot(normal) < -SlowestPush && level.Dot(normal) < -SlowestPush && handedLevel.Dot(normal) < 0f)
            {
                var slid = own.Slide(normal);
                own = (up * own.Dot(up)) + (level.Dot(slid) < 0f ? Vector2.Zero : slid.Slide(up));
            }
        }

        bool lands = !rises && handed.Dot(up) <= 0f && (wasOnFloor || own.Dot(body.GetFloorNormal()) < 0f);
        return stands && lands ? own.Slide(up) : own;
    }
}
