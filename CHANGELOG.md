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
