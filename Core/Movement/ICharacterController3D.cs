namespace Jmodot.Core.Movement;

using Shared;

/// <summary>
///     The definitive, low-level interface for directly manipulating a Godot 3D physics body.
///     It provides a set of simple, direct, and unambiguous commands to control a body's
///     velocity and execute the final physics step. This is a pure "driver" that contains no
///     gameplay logic or complex state buffering, acting as a standardized adapter for any
///     3D physics node.
/// </summary>
public interface ICharacterController3D : IGodotNodeInterface, IVelocityProvider3D
{
    // --- Core State (Read-Only) ---

    /// <summary>Gets the global position of the physics body in world space.</summary>
    Vector3 GlobalPosition { get; }

    /// <summary>Gets the current linear velocity of the physics body.</summary>
    Vector3 Velocity { get; }

    /// <summary>
    /// Explicit implementation to satisfy IVelocityProvider3D.
    /// Redirects to the standard 'Velocity' property.
    /// </summary>
    Vector3 IVelocityProvider3D.LinearVelocity => Velocity;

    /// <summary> Gets whether the physics body is currently considered to be on the floor. </summary>
    bool IsOnFloor { get; }

    /// <summary> Gets whether the physics body is currently considered to be on a wall. </summary>
    bool IsOnWall { get; }

    /// <summary>
    /// Gets the normal vector of the wall the body is currently colliding with.
    /// Only valid if IsOnWall is true.
    /// </summary>
    Vector3 GetWallNormal();

    /// <summary>
    /// Gets the velocity of the body as it was *before* the last call to Move().
    /// Critical for calculating bounce reflections after collisions have resolved velocity.
    /// </summary>
    Vector3 PreMoveVelocity { get; }

    /// <summary>
    /// The share of <see cref="PreMoveVelocity"/> a carrying current added. The rest was the body's own.
    /// </summary>
    Vector3 PreMoveCurrent { get; }

    /// <summary>
    /// How fast the current carried the body on the last move, on top of <see cref="Velocity"/>. Unlike
    /// <see cref="PreMoveCurrent"/> it leaves out what a fixed surface held back, so a body pinned on a wall is carried
    /// at zero. Another body in the way holds nothing back: the same current may carry that one too. Only an elastic
    /// contact reads it, so a body that answers none need not say.
    /// </summary>
    Vector3 CarriedVelocity => Vector3.Zero;

    /// <summary>
    ///  Get's the last velocity of the character that was NOT zero. Useful for calculations needing a non-zero value (movement, aiming, etc.)
    /// </summary>
    Vector3 LastNonZeroVelocity { get; }

    // --- Core Commands ---

    /// <summary>
    ///     Directly sets the body's entire velocity vector. This is an absolute override,
    ///     discarding any previous velocity from the current frame's calculation. This command
    ///     takes effect during the next `Move()` call.
    /// </summary>
    /// <param name="newVelocity">The exact velocity vector the body should have.</param>
    void SetVelocity(Vector3 newVelocity);

    /// <summary>
    ///     Adds a velocity vector to the body's current velocity. This is the fundamental
    ///     method for applying all momentary forces, such as impulses, gravity, and external
    ///     environmental effects like knockback or wind.
    /// </summary>
    /// <param name="additiveVelocity">The velocity vector to add.</param>
    void AddVelocity(Vector3 additiveVelocity);

    /// <summary>
    ///     Executes the final movement for the physics frame using the body's
    ///     current, modified velocity and Godot's internal physics simulation (e.g., MoveAndSlide).
    ///     This method should be called once at the end of all velocity calculations for a frame.
    /// </summary>
    void Move();

    /// <summary>
    ///     <see cref="Move()"/> with a carrying current (wind, water) on top for this step only. Afterwards the
    ///     velocity is the body's own again, by the rule of
    ///     <see cref="Jmodot.Implementation.Physics.CarryingCurrent"/>.
    /// </summary>
    /// <param name="current">The velocity the current adds, zero outside any current.</param>
    void Move(Vector3 current);

    /// <summary>
    ///     Bypasses all physics simulation for one frame and immediately moves the body to the
    ///     specified global position. This is the correct method for spawning, checkpointing,
    ///     or snapping a character to a position.
    /// </summary>
    /// <param name="newGlobalPosition">The target world-space position.</param>
    void Teleport(Vector3 newGlobalPosition);
}
