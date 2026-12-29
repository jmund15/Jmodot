namespace Jmodot.Implementation.Movement;

using System;
using Core.Movement;

/// <summary>
///     An adapter that implements the ICharacterController3D interface
///     for a standard Godot CharacterBody3D node.
/// </summary>
public class CharacterBodyController3D : ICharacterController3D
{
    // Closer than this, in metres, two solid bodies are on one spot.
    private const float SameSpot = 0.01f;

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
    public Vector3 LastNonZeroVelocity { get; private set; }

    // The velocity the last two moves that met something came in with, and the physics step of each.
    private (Vector3 Velocity, ulong Step)? _met;
    private (Vector3 Velocity, ulong Step)? _metBefore;

    /// <inheritdoc/>
    public Vector3 ArrivalVelocity
    {
        get
        {
            if (!IsRecent(_met)) { return _body.Velocity; }

            // The step after a contact can press on it again, slower: the faster one is the one it flew into.
            return IsRecent(_metBefore) && _metBefore!.Value.Velocity.LengthSquared() > _met!.Value.Velocity.LengthSquared()
                ? _metBefore.Value.Velocity
                : _met!.Value.Velocity;
        }
    }

    private static bool IsRecent((Vector3 Velocity, ulong Step)? met)
        => met is { } contact && Engine.GetPhysicsFrames() - contact.Step <= 1;

    public void SetVelocity(Vector3 newVelocity)
    {
        this._body.Velocity = newVelocity;
    }

    public void AddVelocity(Vector3 additiveVelocity)
    {
        this._body.Velocity += additiveVelocity;
    }

    public void Move()
    {
        PreMoveVelocity = _body.Velocity;
        var start = _body.GlobalPosition;
        _body.MoveAndSlide();
        if (_body.GetSlideCollisionCount() > 0)
        {
            StayIfPushedAlong(start);
            (_metBefore, _met) = (_met, (PreMoveVelocity, Engine.GetPhysicsFrames()));
        }

        if (_body.Velocity.LengthSquared() > 1e-6f)
        {
            LastNonZeroVelocity = _body.Velocity;
        }
    }

    // The physics server sees a body where it went only after the step. Two bodies on one spot are therefore pushed
    // the same way, each out of the place the other has just left, and land together again, step after step. The one
    // that lands on the other stays where it was instead.
    private void StayIfPushedAlong(Vector3 start)
    {
        var walked = PreMoveVelocity.Length() * (float)_body.GetPhysicsProcessDeltaTime();
        if (start.DistanceTo(_body.GlobalPosition) <= walked + SameSpot) { return; }

        for (var i = 0; i < _body.GetSlideCollisionCount(); i++)
        {
            if (_body.GetSlideCollision(i).GetCollider() is not CharacterBody3D other
                || other.GlobalPosition.DistanceTo(_body.GlobalPosition) >= SameSpot) { continue; }

            _body.GlobalPosition = start;
            return;
        }
    }

    public void Teleport(Vector3 newGlobalPosition)
    {
        this._body.GlobalPosition = newGlobalPosition;
    }
}
