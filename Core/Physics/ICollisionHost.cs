namespace Jmodot.Core.Physics;

using Godot;
using Jmodot.Core.Health;
using Jmodot.Core.Identification;
using Jmodot.Core.Movement;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Physics.Collision;

/// <summary>
/// A collision host whose velocity a strategy reads and writes through an <see cref="ICharacterController3D"/>,
/// whether that controller or the physics engine moves the body
/// (spells, ingredients, thrown objects). Specializes the body-agnostic
/// <see cref="ICollisionResponseHost"/> by supplying both response members from the controller:
/// - <see cref="ICollisionResponseHost.CollisionImpactVelocity"/> → the controller's pre-move velocity.
/// - <see cref="ICollisionResponseHost.EnactCollisionResponse"/> → runs the selected strategy against
///   this controller-backed host.
///
/// Both are default interface members, so existing kinematic implementers adopt the supertype with
/// no changes. Inherits <see cref="IDamageable"/> (self-damage; health-less hosts no-op TakeDamage),
/// <see cref="IIdentifiable"/> (category resolution), and <see cref="IGodotNodeInterface"/> (node
/// access for collision-exception wiring + <see cref="IImpactable"/> blackboard discovery) via the supertype.
/// </summary>
public interface ICollisionHost : ICollisionResponseHost
{
    /// <summary>
    /// The physics driver used to read pre-move velocity and write post-collision velocity.
    /// </summary>
    ICharacterController3D Controller { get; }

    /// <summary>
    /// The stream this body's random bounce deviation draws from. It is the same instance on every read, so
    /// successive bounces advance it: the one a spawner set, or an unseeded one until then. A pooled host drops it
    /// on reset.
    /// </summary>
    JmoRng BounceRng { get; set; }

    Vector3 ICollisionResponseHost.CollisionImpactVelocity => Controller.PreMoveVelocity;

    PhysicsApplyResult ICollisionResponseHost.EnactCollisionResponse(
        ICollisionPhysicsStrategy? strategy, CollisionContact contact, float velocityRetention)
        => strategy?.Apply(this, contact, velocityRetention) ?? PhysicsApplyResult.Failed;
}
