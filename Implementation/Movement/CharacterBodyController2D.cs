namespace Jmodot.Implementation.Movement;

using System;
using Core.Movement;

/// <summary>
///     An adapter that implements the ICharacterController2D interface
///     for a standard Godot CharacterBody2D node.
/// </summary>
public class CharacterBodyController2D : ICharacterController2D
{
    private readonly CharacterBody2D _body;

    public CharacterBodyController2D(CharacterBody2D body)
    {
        ArgumentNullException.ThrowIfNull(body);
        _body = body;
    }

    public Node GetUnderlyingNode()
    {
        return _body;
    }

    public Vector2 GlobalPosition => _body.GlobalPosition;
    public Vector2 Velocity => _body.Velocity;
    public bool IsOnFloor => _body.IsOnFloor();
    public bool IsOnWall => _body.IsOnWall();

    public Vector2 GetWallNormal() => _body.GetWallNormal();

    public Vector2 PreMoveVelocity { get; private set; }
    public Vector2 LastNonZeroVelocity { get; private set; }

    private Vector2 _metAt;
    private ulong? _metOn;

    /// <summary>Whether a move in this physics step or the one before it met something.</summary>
    private bool JustMet => _metOn is { } step && Engine.GetPhysicsFrames() - step <= 1;

    /// <inheritdoc/>
    public Vector2 ArrivalVelocity => JustMet ? _metAt : _body.Velocity;

    public void SetVelocity(Vector2 newVelocity)
    {
        _body.Velocity = newVelocity;
    }

    public void AddVelocity(Vector2 additiveVelocity)
    {
        _body.Velocity += additiveVelocity;
    }

    public void Move()
    {
        PreMoveVelocity = _body.Velocity;
        _body.MoveAndSlide();
        // The step after a contact can press on it again, slower: the contact is still the one it flew into.
        if (_body.GetSlideCollisionCount() > 0 && (!JustMet || PreMoveVelocity.LengthSquared() > _metAt.LengthSquared()))
        {
            (_metAt, _metOn) = (PreMoveVelocity, Engine.GetPhysicsFrames());
        }

        if (_body.Velocity.LengthSquared() > 1e-6f)
        {
            LastNonZeroVelocity = _body.Velocity;
        }
    }

    public void Teleport(Vector2 newGlobalPosition)
    {
        _body.GlobalPosition = newGlobalPosition;
    }
}
