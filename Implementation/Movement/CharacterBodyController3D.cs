namespace Jmodot.Implementation.Movement;

using System;
using Core.Movement;
using Physics;

/// <summary>
///     An adapter that implements the ICharacterController3D interface
///     for a standard Godot CharacterBody3D node.
/// </summary>
public class CharacterBodyController3D : ICharacterController3D
{
    private readonly CharacterBody3D _body;

    public CharacterBodyController3D(CharacterBody3D body)
    {
        ArgumentNullException.ThrowIfNull(body);
        this._body = body;
    }

    public Node GetUnderlyingNode()
    {
        return this._body;
    }

    public Vector3 GlobalPosition => this._body.GlobalPosition;
    public Vector3 Velocity => this._body.Velocity;
    public bool IsOnFloor => this._body.IsOnFloor();
    public bool IsOnWall => this._body.IsOnWall();

    public Vector3 GetWallNormal() => this._body.GetWallNormal();

    public Vector3 PreMoveVelocity { get; private set; }
    public Vector3 PreMoveCurrent { get; private set; }
    public Vector3 LastNonZeroVelocity { get; private set; }

    private Vector3 _carried;
    private ulong _movedAt;

    /// <remarks>Zero for a body nothing has moved since the last frame, such as one that is held or frozen.</remarks>
    public Vector3 CarriedVelocity => Engine.GetPhysicsFrames() - _movedAt <= 1 ? _carried : Vector3.Zero;

    public void SetVelocity(Vector3 newVelocity)
    {
        this._body.Velocity = newVelocity;
    }

    public void AddVelocity(Vector3 additiveVelocity)
    {
        this._body.Velocity += additiveVelocity;
    }

    public void Move() => Move(Vector3.Zero);

    public void Move(Vector3 current)
    {
        PreMoveCurrent = current;
        PreMoveVelocity = _body.Velocity + current;
        _carried = CarriedSlide.Move(_body, current);
        _movedAt = Engine.GetPhysicsFrames();
        if (_body.Velocity.LengthSquared() > 1e-6f)
        {
            LastNonZeroVelocity = _body.Velocity;
        }
    }

    public void Teleport(Vector3 newGlobalPosition)
    {
        this._body.GlobalPosition = newGlobalPosition;
    }
}
