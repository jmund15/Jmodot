# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.

- Jmodot.props (new): a game writes `<Import Project="Jmodot/Jmodot.props" />` below the PropertyGroup of its project file and removes the lines it replaces (LangVersion, Nullable, CopyLocalLockFileAssemblies, the Tracy-CSharp package, the Jmodot\obj exclude). Debug drawing now compiles only with JMODOT_DEBUG_DRAW, which the props define when addons/debug_draw_3d is in the project.
- `CombatEffectType` is removed: use `CombatTag`.
- `ICombatTarget` is removed: use `ICombatant`.
- `BlackboardProvisionConfig` is removed: use `IBlackboardProvider`.
- `IBlackboardGraphProvider` is removed: nothing replaces it.
- `BBScopeTags` is removed: it was empty; a game declares its own scope tags in a class of its own.
- `IRigidController2D` is removed: nothing replaces it.
- `ForceContext` and `ForceContext2D` are removed: nothing wrote them.
- `IMemoryDecayStrategy` is removed: use `MemoryDecayStrategy`.
- `AnimDirectionStrategy` is removed: nothing replaces it.
- `BBDataSig` loses 22 keys nothing read or wrote (MoveComp, VelComp, DetectComp, SquadComp, MovementSM, AISM, RobberBag, RobberEffects, ClimberComp, CurrentAttackType, GroundNormalAttack, GroundSpecialAttack, WallNormalAttack, WallSpecialAttack, EaterComp, EatableComp, OccupantComp, JumpsLeft, OwnedVehicle, TargetOrOccupiedVehicleSeat, TargetOrOccupiedVehicle, VelocityGatedPayload): a game declares the keys it uses in its own class marked `[BBKeyClass]`.
- `IVariantModifier`, `VariantModifierStageRule`, `VariantOverrideStageRule`, `VariantCalculationStrategy`, `VariantModifiableProperty` and `VariantOverrideModifier` are removed: nothing replaces them; a stat is decimal, whole or yes/no.
- `StatContextReceiver2D` and `IStatContextProvider` are removed: a zone acts on the body that enters it, through its `IStatProvider`.
- `IComponentLifecycle` is removed: use `IComponent`, which has both members.
- The 3D-model animation is removed, with nothing in its place: `IAnim3DController`, `ModelAnimParameterSource`, `IMeshComponent`, `AnimationTreeController`, `LocomotionParameterSource`, `MeshInstance3DComponent`, `ModelAnimationOrchestrator` and `ModelStyleParameterSource`.
- The sprite-sheet importer is removed, with nothing in its place: `AAA`, `AAADirection`, `AAAParameters`, `DirectionType`, `SpriteType`, `aaa.gd`, `post_import.gd` and `post_import_AnimatedSprite3D.gd`. An `.import` file that names one of the two post-import scripts needs that line cleared.
- `AffinityCurveModifier` and `Jmodot.Implementation.AI.BehaviorTree.Utility.ConsiderationModifier` are removed: use `AffinityConsiderationModifier` and `Jmodot.Implementation.AI.UtilityAI.ConsiderationModifier`.
- `Jmodot.Examples.Movement.Strategies.InstantMovementStrategy2D` is removed: use `MagnitudeScaledInstantMovementStrategy2D` (minimum 0, threshold 1), which passes stick strength through as the sample did.
- `NumericalConditionType` and `NumericalConditionLogic` move from the namespace `Jmodot.Implementation.AI.HSM.TransitionConditions` to `Jmodot.Core.Shared`: add that `using` where code names them. Saved files need no change.
