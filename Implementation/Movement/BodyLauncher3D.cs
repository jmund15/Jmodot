namespace Jmodot.Implementation.Movement;

using Godot;
using Jmodot.Core.Actors;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Movement;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Shared;

/// <summary>
/// The one way to throw a body. It asks, in order: the body's own <see cref="ILaunchable3D"/>, the
/// <see cref="IMovementProcessor3D"/> on its blackboard, then whether it is a <see cref="RigidBody3D"/>.
/// A launch always adds to the body's speed.
/// </summary>
public static class BodyLauncher3D
{
    /// <summary>Whether <paramref name="body"/> is a kind of body that can be launched at all.</summary>
    public static bool CanLaunch(Node body)
        => GodotObject.IsInstanceValid(body)
           && (body is ILaunchable3D or RigidBody3D || TryGetProcessor(body, out _));

    /// <summary>
    /// Adds <paramref name="velocity"/> (world space, metres per second) to the body's speed. False when
    /// nothing was done: the body cannot be launched, its movement is suspended, or it is a frozen rigid body.
    /// </summary>
    public static bool TryLaunch(Node body, Vector3 velocity)
    {
        if (!GodotObject.IsInstanceValid(body)) { return false; }

        if (body is ILaunchable3D launchable)
        {
            launchable.Launch(velocity);
            return true;
        }

        if (TryGetProcessor(body, out var processor))
        {
            if (processor!.IsSuspended) { return false; }
            processor.ApplyImpulse(velocity);
            return true;
        }

        if (body is not RigidBody3D { Freeze: false } rigid) { return false; }

        // An impulse composes with others of the same tick, but needs a physics space; outside one the
        // speed is stored on the node.
        if (PhysicsServer3D.BodyGetSpace(rigid.GetRid()).IsValid)
        {
            rigid.ApplyCentralImpulse(velocity * rigid.Mass);
        }
        else
        {
            rigid.LinearVelocity += velocity;
        }
        return true;
    }

    private static bool TryGetProcessor(Node body, out IMovementProcessor3D? processor)
    {
        processor = null;
        return body.TryGetFirstChildOfInterface<IBlackboard>(out var bb) && bb != null
            && bb.TryGet(BBDataSig.MovementProcessor, out processor) && processor != null;
    }
}
