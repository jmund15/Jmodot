namespace Jmodot.Core.Physics;

using Godot;
using Jmodot.Core.Shared;

/// <summary>
/// Interface for entities that participate in elastic collision resolution.
/// Applicable to gameplay entities (PhysicsInteractionComponent) and
/// future surface materials (e.g., ice wall, rubber wall).
/// The collision formula treats all implementors uniformly — a wall is just
/// an entity with infinite stability and zero velocity.
/// </summary>
public interface IImpactable : IGodotNodeInterface
{
    /// <summary>Whether this entity participates in two-body elastic collision resolution.</summary>
    bool ParticipatesInElasticCollisions { get; }

    /// <summary>
    /// Resistance to being moved by a contact. Elastic contacts read inertia as Mass * (1 + Stability), the same
    /// split knockback uses: Stability resists, Mass sets how much speed a push buys.
    /// </summary>
    float Stability { get; }

    /// <summary>
    /// How heavy this entity is in elastic contacts, positive and finite. Below 1 it leaves a contact faster than
    /// an equal body would, up to (1 + restitution) times the closing speed; above 1 it moves less.
    /// </summary>
    float Mass => 1f;

    /// <summary>This entity's own velocity, without a current that carries it. An impact changes this one.</summary>
    Vector3 Velocity { get; }

    /// <summary>
    /// What a current (wind, water) adds to <see cref="Velocity"/> as it carries this entity, zero where a fixed
    /// surface holds it. A contact closes at the sum of the two, so two bodies in one current meet as they would in still air.
    /// </summary>
    Vector3 CarriedVelocity => Vector3.Zero;

    /// <summary>
    /// Entity's material bounciness for entity-entity collisions.
    /// Combined with the other entity's restitution via geometric mean: sqrt(a * b).
    /// Range 0..1: 0 = perfectly inelastic (thud), 1 = perfectly elastic (billiard ball).
    /// </summary>
    float BounceRestitution { get; }

    /// <summary>
    /// Apply the resolved post-collision velocity to this entity.
    /// Implementation should compute the delta and apply as impulse to preserve other forces.
    /// </summary>
    /// <param name="source">
    /// The node whose contact caused the impact. Implementations that attribute the contact to its
    /// source read it; the rest ignore it. Null when the caller has no source.
    /// </param>
    void ApplyImpactVelocity(Vector3 newVelocity, Node? source = null);

    /// <summary>
    /// How steeply this entity's kick from an elastic contact climbs, in degrees above its horizontal heading: the
    /// kick keeps its horizontal speed and gains the matching upward speed, so a struck body pops into the air.
    /// It shapes this entity's own velocity change on either side of the contact. 0 keeps it level.
    /// </summary>
    float LaunchLiftDegrees => 0f;
}
