# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.


- `Map<T1, T2>.Remove(T2)` is now `RemoveBySecond`: a call that removes by the second value uses the new name. `Remove(T1)` is unchanged.
- `EditorHelpInstallation` now installs the doc tooltips too. A game with its own doc-tooltip plugin (`addons/csharp_doc_tooltips`, calling `DocTooltipInstallation.Install`) deletes that folder, removes it from `editor_plugins/enabled` and keeps the `jmodot_editor_help` plugin. The project setting `addons/csharp_doc_tooltips/create_dialog_descriptions` is now `addons/jmodot_editor_help/create_dialog_descriptions`; a saved value moves over on the first load.
- `PointCloudShapeStrategy.Generate(scale, params)` -> `PointCloudSampler.Sample(shape, scale, params)`. A game's own shape now overrides `GetHalfExtents`, `IsInside`, `ComputeVolume` and `ComputeArea` only (and `GetPlaneHalfExtents` / `IsInsidePlane` when its flat form is not its section at Z = 0). The same seed gives other points than before.
- `PointCloudGenerator.GenerateInSphere`, `GenerateInEllipsoid`, `GenerateInSlice` -> removed; call `PointCloudGenerator.GeneratePoints` with a config that names the shape.
- `PointCloudSlice` -> removed; set `YMinNormalized` / `YMaxNormalized` on the params.
- `PointCloudConfig.CreateDefault`, `CreateDense`, `CreateSparse` -> removed; author a `PointCloudConfig` resource.
- `PointCloudGenerator.IsInsideSphere`, `IsInsideEllipsoid`, `IsInsideCircle`, `IsInsideEllipse` -> a shape's `IsInside` or `IsInsidePlane`.
- `PointCloudGenerator.GenerateRandomPointInSphere`, `GenerateRandomPointInEllipsoid`, `GenerateRandomPointInCircle`, `GenerateRandomPointInEllipse`, `GenerateRandomInCircle`, `GenerateFlatCircle`, `GeneratePoissonGeneric`, `GeneratePoissonSliceGeneric`, `GenerateUniformGeneric` -> `PointCloudSampler.Sample`.
- `PointCloudGenerator.ApplyJitter`, `ApplyJitter2D`, `CalculateMinDistance` -> removed; the sampler jitters and spaces its own points.
- `IAnimationOrchestrator.StartAnimOverDuration` has no default body any more. A game that implements the interface itself must implement it: the fitted speed belongs to that clip and ends with it. A caller that reset the speed to 1 after a fitted clip can drop the reset.
- `AISteeringProcessor2D` is removed and `AISteeringProcessor3D.ApplyTurnRateLimit` with it: both are `TurnLimit.Apply` in `Jmodot.Implementation.Movement.TurnRate`. Change the call.
- `GrabTargetScorer` and `GrabTargetingConfig` are removed with no replacement. A game that scored grab targets with them keeps its own copy.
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
- The damage chart is in the library. `EffectivenessChart`, `EffectivenessEntry`, `EffectivenessCellKind`, `EffectivenessResolver`, `EffectivenessDiagnostics`, `EffectivenessTier`, `EffectivenessTierMapper`, `ICategoryWeightProvider` and `IdentityChannels` are now in `Jmodot.Core.Combat.Effectiveness`, and `CategoryPairMatcher` is in `Jmodot.Core.Identification`. A game that had its own copy deletes it, adds `global using Jmodot.Core.Combat.Effectiveness;`, and points its chart file's two script paths at `res://Jmodot/Core/Combat/Effectiveness/`.
- The weight math `EffectivenessWeights.FromStrength` and `ResolveWeights` is now `CategoryWeights.FromStrength` and `ResolveWeights`.
- The effectiveness dashboard panel and `EffectivenessGridModel` are in `Jmodot.Tools.EffectivenessDashboard`. The game's plug-in creates the panel with two functions: the chart's path, and the categories to show. `EffectivenessGridModel.LoadAxisRoster` is gone: the game lists its own categories.
- `SafeResourceSaver` is now in the library (`Jmodot.Implementation.Shared`). A game that had its own deletes it, and adds `global using SafeResourceSaver = Jmodot.Implementation.Shared.SafeResourceSaver;` to keep its callers as they are.
- `CodeWarmup`, `ManagedShutdown` and the first-chance exception logger are now in the library, switched by the new `RuntimeHooks` node. A game that wired its own removes that code, puts a `RuntimeHooks` node first in an autoload scene with its namespaces, and calls `RuntimeHooks.Instance?.StartWarmup()` from its first screen. `CodeWarmup.Start` now takes the namespaces to compile and to skip.
- `ISpatialPort` now extends `IGraphPort`, and `ISpatialNodeTemplate` extends `INodeTemplate`: a game's door or room class that has a size must implement the graph members too (name, type; template id, ports, role). A class that already implements both needs no change.
- `PortCompatibility.Matches` no longer throws for a door without a size: it judges that pair by type. Two doors with a size now also need one height (`ElevationCells`).
- Floor generation joins rooms only through doors that fit by type, width and height, and a loop now leaves and rejoins by the fitting doors nearest each other. A seed with a loop can give another floor; re-make any floor a game saved from a seed.
- The sprite pose types moved into the library: `SpritePoseLayers`, `SpritePoseLayer`, `SpritePoseProfile`, `SpritePosePlayer`, `SpritePoseKind`, `SpritePoseDriver` and `SpritePoseSample` are in `Jmodot.Implementation.Visual.Sprite`. A game changes its `using` lines and each saved script path (`res://Jmodot/Implementation/Visual/Sprite/`), and reads the player from the blackboard by `BBDataSig.SpritePosePlayer`.
- The clip speed types (`AnimSpeedProfile`, its set, entries, state and modifiers, `VelocityScaleModifier`, `TimeDecayModifier`) moved to `Jmodot.Implementation.Visual.Animation.Speed`: change `using` lines and saved script paths.
- `FreeDestroyStrategy` moved to `Jmodot.Core.Visual.DestroyStrategies`, beside its base: change `using` lines and saved script paths.
- `VfxArtMarker` moved to `Jmodot.Implementation.Visual`: change `using` lines and saved script paths.
- `SelectedAnimVariantSource` moved to `Jmodot.Implementation.Visual.Animation.Sprite`. `VariantSelector` and `VariantContext` are in `Jmodot.Core.Visual.Animation.Variants`, `CycleVariantSelector` and `RandomVariantSelector` in `Jmodot.Implementation.Visual.Animation.Variants`: change `using` lines and saved script paths. Its seed kind is `SeedKinds.AnimVariant`, so a game that registered `anim_variant` removes its own copy.
