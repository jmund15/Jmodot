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
