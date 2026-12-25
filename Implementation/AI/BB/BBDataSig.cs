namespace Jmodot.Implementation.AI.BB;

using Jmodot.Core.Shared.Attributes;

/// <summary>
///     Provides a centralized and performant registry of StringName keys for use with the Blackboard system.
///     Using a static registry combines the performance benefits of StringName with the discoverability and
///     typo-prevention of enums.
/// </summary>
/// <remarks>Use partial to allow for extensions for each new Godot Project.</remarks>
[BBKeyClass]
public static partial class BBDataSig
{
    #region CORE_PROPERTIES

    public static readonly StringName Agent = new("Agent");
    public static readonly StringName Sprite = new("Sprite");
    public static readonly StringName AnimationOrchestrator = new("AnimationOrchestrator");
    public static readonly StringName AnimationComponent = new("AnimationComponent");
    public static readonly StringName VisualComposer = new("VisualComposer");
    public static readonly StringName VisualEffectController = new("VisualEffectController");
    public static readonly StringName VisualEffectService = new("VisualEffectService");

    /// <summary>The entity's <see cref="Jmodot.Implementation.Visual.Sprite.SpritePosePlayer"/>, which provides itself.</summary>
    public static readonly StringName SpritePosePlayer = new("SpritePosePlayer");
    public static readonly StringName IntentSource = new("IntentSource");

    /// <summary>
    /// Typed component reference for the actor's
    /// <see cref="Jmodot.Implementation.Interaction.InteractorComponent3D"/>. Consumers read
    /// <c>CurrentTarget</c> live off the cached reference; the component provisions itself in Phase 0.
    /// </summary>
    public static readonly StringName Interactor = new("Interactor");

    /// <summary>The interactor's target, distinct from the AI's remembered primary target.</summary>
    public static readonly StringName CurrentTarget = new("CurrentTarget");

    /// <summary>The AI primary-target memory, a <see cref="Jmodot.Core.AI.Perception.Perception3DInfo"/>; not the interactor's <see cref="CurrentTarget"/>.</summary>
    public static readonly StringName PrimaryTargetMemory = new("PrimaryTargetMemory");
    public static readonly StringName CharacterController = new("CharacterController");
    public static readonly StringName MovementProcessor = new("MovementProcessor");
    public static readonly StringName MoveComp = new("MoveComp");
    public static readonly StringName VelComp = new("VelComp");
    public static readonly StringName Stats = new("Stats");
    public static readonly StringName HealthComponent = new("HealthComponent");
    public static readonly StringName HurtboxComponent = new("HurtboxComponent");
    public static readonly StringName HitboxComponent = new("HitboxComponent");
    public static readonly StringName StatusEffects = new("StatusEffectComponent");
    /// <summary>A bool: true while a <c>BehaviorSuppressedState</c> runs on this entity, false otherwise.</summary>
    public static readonly StringName BehaviorSuppressed = new("BehaviorSuppressed");
    public static readonly StringName AINavComp = new("AINavComp");
    public static readonly StringName DetectComp = new("DetectComp");
    public static readonly StringName SquadComp = new("SquadComp");
    public static readonly StringName Affinities = new("Affinities");
    public static readonly StringName EmotionalState = new("EmotionalState");
    public static readonly StringName MovementSM = new("MovementSM");
    public static readonly StringName AISM = new("AISM");

    #endregion

    #region Combat
    public static readonly StringName CombatantComponent = new("CombatantComponent");
    public static readonly StringName CombatLogger = new("CombatLogger");
    public static readonly StringName CombatLog = new("CombatLog");
    public static readonly StringName KnockbackComponent = new("KnockbackComponent");
    #endregion

    #region Body
    public static readonly StringName SegmentedBody = new("SegmentedBody");
    public static readonly StringName BodySegment = new("BodySegment");
    #endregion

    #region ROBBER_PROPERTIES

    public static readonly StringName RobberBag = new("RobberBag");
    public static readonly StringName RobberEffects = new("RobberEffects");

    #endregion

    #region RAMPAGE_PROPERTIES

    public static readonly StringName ClimberComp = new("ClimberComp");
    public static readonly StringName CurrentAttackType = new("CurrentAttackType");
    public static readonly StringName GroundNormalAttack = new("GroundNormalAttack");
    public static readonly StringName GroundSpecialAttack = new("GroundSpecialAttack");
    public static readonly StringName WallNormalAttack = new("WallNormalAttack");
    public static readonly StringName WallSpecialAttack = new("WallSpecialAttack");
    public static readonly StringName EaterComp = new("EaterComp");
    public static readonly StringName EatableComp = new("EatableComp");
    public static readonly StringName OccupantComp = new("OccupantComp");
    public static readonly StringName JumpsLeft = new("JumpsLeft");
    public static readonly StringName EntitySeed = new("EntitySeed");

    #endregion

    #region AI

    public static readonly StringName PerceptionComp = new("PerceptionComponent");
    /// <summary>
    /// AISteeringProcessor3D reference. Pre-registered on BB during entity init
    /// (before Phase 4) so IComponent consumers can resolve it during Initialize().
    /// </summary>
    public static readonly StringName SteeringComp = new("SteeringComponent");

    /// <summary>
    /// MovementQuirkProcessor3D reference. Absent when the entity authors no quirk processor.
    /// </summary>
    public static readonly StringName MovementQuirkProcessor = new("MovementQuirkProcessor");

    #region AI_PROPERTIES

    public static readonly StringName OwnedVehicle = new("OwnedVehicle");
    public static readonly StringName TargetOrOccupiedVehicleSeat = new("TargetOrOccupiedVehicleSeat");
    public static readonly StringName TargetOrOccupiedVehicle = new("TargetOrOccupiedVehicle");

    #endregion

    #endregion

    #region SPELL_PROPERTIES

    /// <summary>
    /// The cast direction stored at spell initialization time.
    /// Used by direction strategies to avoid race condition where velocity isn't available yet
    /// (ApplyImpulse is async, velocity only set in next physics tick).
    /// </summary>
    public static readonly StringName SpellCastDirection = new("SpellCastDirection");

    /// <summary>
    /// The normalized cast force (0.0-1.0) stored at spell initialization time.
    /// Used by growth effects and other charge-dependent behaviors.
    /// </summary>
    public static readonly StringName SpellCastForce = new("SpellCastForce");

    /// <summary>
    /// Component that handles reaction system wiring for IReactionTarget entities.
    /// Auto-subscribes to hitbox events and routes through ReactionResolver.
    /// </summary>
    public static readonly StringName ReactionComponent = new("ReactionComponent");

    /// <summary>
    /// VelocityGatedPayloadManager for passive spell mode.
    /// Set when collision module transitions to PassiveCollisionResponse.
    /// </summary>
    public static readonly StringName VelocityGatedPayload = new("VelocityGatedPayload");

    /// <summary>
    /// Component resolving an aim direction to the caster's hand-ring world position —
    /// the default spell spawn origin. Published by casters whose hand visual rides an
    /// aim ring; absent on casters without one (they fall back to node position).
    /// </summary>
    public static readonly StringName AimRingPositioner = new("AimRingPositioner");

    #endregion

    #region SQUAD_PROPERTIES

    /// <summary>
    /// The squad's current directive (a <see cref="Jmodot.Core.AI.Squad.SquadDirectiveDefinition"/>), published on the squad
    /// blackboard graph by <see cref="Jmodot.Implementation.AI.Squad.SquadDirectiveBrain"/>. Members read it via <c>TryGetUp</c>; HSM
    /// conditions match it hierarchically. Stored directly (no wrapper) — a Category-derived Resource.
    /// </summary>
    public static readonly StringName SquadDirective = new("SquadDirective");

    #endregion

    #region FORMATION_PROPERTIES

    /// <summary>
    /// The slot index assigned to this member within the squad formation.
    /// Stored on the member's blackboard. -1 = unassigned.
    /// </summary>
    public static readonly StringName FormationSlotIndex = new("FormationSlotIndex");

    /// <summary>
    /// Dictionary mapping slot indices to world positions.
    /// Stored on the squad blackboard for all members to read.
    /// Type: Dictionary&lt;int, Vector3&gt;
    /// </summary>
    public static readonly StringName FormationSlotPositions = new("FormationSlotPositions");

    /// <summary>
    /// The Node3D reference to the current formation leader.
    /// Stored on the squad blackboard.
    /// </summary>
    public static readonly StringName FormationLeader = new("FormationLeader");

    /// <summary>
    /// Whether formation positioning is currently active.
    /// Stored on the squad blackboard.
    /// </summary>
    public static readonly StringName FormationActive = new("FormationActive");

    #endregion

    #region FORCE_DETECTION_COMPONENTS

    /// <summary>
    /// Typed component reference for the actor's <see cref="Jmodot.Implementation.Actors.ExternalForceReceiver3D"/>. The
    /// canonical receiver-shaped query source: HSM transition conditions read
    /// <c>GetCaptureForce(target)</c> / <c>GetDominantForceSource(target)</c>; damage
    /// attribution falls back here when no transient knockback dominates the CombatLog window.
    /// </summary>
    public static readonly StringName ExternalForceReceiver = new("ExternalForceReceiver");

    /// <summary>
    /// Typed component reference for the actor's <see cref="Jmodot.Implementation.Actors.ImpactDetector"/>. Consumers subscribe
    /// to <c>Impacted</c> events directly; classification (wall/floor/entity) is the
    /// consumer's job via <c>ImpactInfo</c> helpers or the Category system.
    /// </summary>
    public static readonly StringName ImpactDetector = new("ImpactDetector");

    #endregion

    #region GRAB_HOLD_THROW

    /// <summary>
    /// Reference to the holder component that physically holds a grabbed node (e.g. a hand).
    /// Runtime key value "HandMovementComponent" kept stable for backwards compatibility.
    /// </summary>
    public static readonly StringName HolderComponent = new("HandMovementComponent");
    public static readonly StringName GrabberHolding = new("Grabber_Holding");

    #endregion

    #region ATTACHMENT

    /// <summary>
    /// The entity's <see cref="Jmodot.Implementation.Interaction.Attachment.AttachmentHostComponent3D"/> — present only on entities that can be ridden.
    /// Capability discovery still goes through <see cref="Jmodot.Core.Interaction.IAttachmentHost"/> on the TARGET's node tree; this
    /// key is how an entity's OWN components reach their sibling host — a melee state resolving the
    /// host it must shake riders off, and a caster component doing the same on every cast.
    /// </summary>
    public static readonly StringName AttachmentHost = new("AttachmentHost");

    /// <summary>The entity's <see cref="Jmodot.Implementation.Interaction.Attachment.AttachmentShakerComponent"/> — present only on bodies that shake their own riders off, so an attack the body makes can throw one.</summary>
    public static readonly StringName AttachmentShaker = new("AttachmentShaker");

    /// <summary>The entity's <see cref="Jmodot.Implementation.Interaction.Attachment.AttachmentRiderComponent3D"/> — present only on entities that can latch onto a host.</summary>
    public static readonly StringName AttachmentRider = new("AttachmentRider");

    #endregion

    #region PHYSICS

    /// <summary>The entity's <see cref="Jmodot.Core.Physics.IImpactable"/>, which <see cref="Jmodot.Implementation.Physics.ImpactPhysics"/> routes impacts through.</summary>
    public static readonly StringName PhysicsInteraction = new("PhysicsInteraction");

    #endregion
}
