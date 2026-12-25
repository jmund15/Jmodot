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
