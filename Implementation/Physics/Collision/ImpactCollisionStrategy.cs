namespace Jmodot.Implementation.Physics.Collision;

using Godot;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Physics;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Combat;
using Jmodot.Implementation.Physics;
using Jmodot.Implementation.Shared;

/// <summary>
/// Unified collision physics strategy using elastic collision resolution.
/// Physics-correct bounce and entity-entity elastic collision resolution.
///
/// Two paths through one formula (ImpactPhysics.ResolveElasticCollision):
/// 1. Entity-entity: Both entities have IImpactable → combined COR, real mass/velocity,
///    deduplication via ImpactFrameTracker, both velocities updated.
/// 2. Surface (fallback): Collider has no IImpactable → stabilityB=MAX, velocityB=Zero,
///    velocityRetention used as COR → formula degenerates to simple reflection * COR.
///
/// BounceRandomness stays on this strategy (collision-level config, not entity property).
/// </summary>
[GlobalClass, Tool]
public partial class ImpactCollisionStrategy : CollisionPhysicsStrategy
{
    [Export(PropertyHint.Range, "0,1")] public float BounceRandomness { get; set; } = 0f;

    public override PhysicsApplyResult Apply(ICollisionHost host, CollisionContact contact, float velocityRetention)
    {
        var controller = host.Controller;

        var normal = contact.Normal;
        var current = controller.PreMoveCurrent;
        var own = controller.PreMoveVelocity - current;
        var struck = CarryingCurrent.Strike(own, current, normal);

        var selfImpactable = ImpactPhysics.FindImpactable(host.GetUnderlyingNode());
        var targetImpactable = ImpactPhysics.FindImpactable(contact.Collider);
        bool targetIsElastic = targetImpactable is { ParticipatesInElasticCollisions: true }
            && selfImpactable is { ParticipatesInElasticCollisions: true };

        // Read before the solve, which pushes the target.
        var targetVelocity = targetIsElastic ? targetImpactable!.Velocity : Vector3.Zero;
        var targetCarried = targetIsElastic ? targetImpactable!.CarriedVelocity : Vector3.Zero;
        var targetMotion = targetVelocity + targetCarried;

        ImpactSolveResult result;

        if (targetIsElastic)
        {
            result = ImpactPhysics.ResolveEntityContact(host.GetUnderlyingNode(), contact.Collider,
                struck, normal);
            if (!result.IsValid) { return PhysicsApplyResult.Skipped; }
        }
        else
        {
            // Surface bounce — velocityRetention used as COR, wall has infinite mass
            float selfStability = selfImpactable?.Stability ?? 0f;

            result = ImpactPhysics.ResolveElasticCollision(
                struck, Vector3.Zero,
                selfStability, float.MaxValue,
                normal, velocityRetention);

            if (!result.IsValid)
            {
                return PhysicsApplyResult.Skipped; // Separating — persist without physics
            }
        }

        // The contact answers the whole strike, and the body keeps the share its own speed earned. A body the current
        // slams into a surface it is already leaving earned none, and keeps what it has built up. What carries the
        // target off faster than the body's own current follows is speed the body never struck with.
        float carriedOff = Mathf.Max(0f, targetCarried.Dot(-normal)) - Mathf.Max(0f, current.Dot(-normal));
        float ownClosing = ImpactPhysics.ClosingSpeed(own, targetVelocity, normal) - Mathf.Max(0f, carriedOff);
        if (ownClosing <= 0f) { return PhysicsApplyResult.Applied; }

        float share = ownClosing / ImpactPhysics.ClosingSpeed(struck, targetMotion, normal);
        var finalVelocity = own + ((result.NewVelocityA - struck) * share);

        if (BounceRandomness > 0)
        {
            finalVelocity = ApplyRandomnessCone(finalVelocity, normal, host.BounceRng);
        }

        controller.SetVelocity(CarryingCurrent.Rebound(finalVelocity, current, normal));
        return PhysicsApplyResult.Applied;
    }

    private Vector3 ApplyRandomnessCone(Vector3 reflectedVelocity, Vector3 normal, JmoRng rng)
    {
        const float MaxBounceDeviationDeg = 45f;
        float maxDeviationDeg = MaxBounceDeviationDeg * BounceRandomness;
        float randomAngle = rng.GetRndInRange(-maxDeviationDeg, maxDeviationDeg);
        float randomAngleRad = Mathf.DegToRad(randomAngle);

        Vector3 rotationAxis = normal.Cross(reflectedVelocity).Normalized();
        if (rotationAxis.IsZeroApprox())
        {
            rotationAxis = Vector3.Up.Cross(reflectedVelocity).Normalized();
            if (rotationAxis.IsZeroApprox())
            {
                rotationAxis = Vector3.Right.Cross(reflectedVelocity).Normalized();
            }
        }

        if (!rotationAxis.IsZeroApprox())
        {
            reflectedVelocity = reflectedVelocity.Rotated(rotationAxis, randomAngleRad);
        }

        return reflectedVelocity;
    }

    public override void ConfigureBody(ICollisionHost host, HitboxComponent3D? hitbox)
    {
        // Impact strategy doesn't need body configuration
    }
}
