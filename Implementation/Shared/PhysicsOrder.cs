namespace Jmodot.Implementation.Shared;

using Godot;

/// <summary>
/// Named physics-process priorities. Godot runs a higher <c>ProcessPhysicsPriority</c> later within a
/// physics frame; 3D movement pumps sit at the default 0 and <see cref="GameClock"/> at
/// <see cref="int.MinValue"/>, so every value here runs after 3D movement and after the clock steps.
/// A 2D body moves later, at <see cref="Movement2D"/>.
/// </summary>
public static class PhysicsOrder
{
    /// <summary>Runs after 3D movement pumps at the default 0, so it reads this tick's moved poses and slide collisions.</summary>
    public const int AfterMovement = 10;

    /// <summary>
    /// Runs after nodes at <see cref="AfterMovement"/>, so it reads the poses they wrote this tick.
    /// </summary>
    /// <remarks>
    /// Known gap: a segment chain whose head is itself a rider is not covered. The chain samples at
    /// <see cref="AfterMovement"/>, before the rider's follow at this priority.
    /// </remarks>
    public const int AfterFollowers = 20;

    /// <summary>
    /// <see cref="Jmodot.Implementation.Components.EntityCore"/>'s state machine: after hitboxes and input (0), so a state
    /// sees a hit on the tick the hitbox lands it.
    /// </summary>
    public const int States = 10;

    /// <summary>
    /// <see cref="Jmodot.Implementation.Actors.MovementComponent2D"/>: after hitboxes (0) and <see cref="States"/>, so a hit
    /// or a state's choice moves the body on the tick it is made.
    /// </summary>
    public const int Movement2D = 20;

    /// <summary>
    /// <see cref="Jmodot.Implementation.Actors.FacingComponent2D"/>: after <see cref="Movement2D"/>, so it turns to the way
    /// the body was steered on this tick.
    /// </summary>
    public const int Facing2D = 30;

    /// <summary>Sets <paramref name="node"/>'s <c>ProcessPhysicsPriority</c> to <paramref name="priority"/> only when it is still 0, so a scene-authored order wins.</summary>
    public static void ApplyIfDefault(Node node, int priority)
    {
        if (node.ProcessPhysicsPriority == 0)
        {
            node.ProcessPhysicsPriority = priority;
        }
    }
}
