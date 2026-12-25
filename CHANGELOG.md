# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.


- `Map<T1, T2>.Remove(T2)` is now `RemoveBySecond`: a call that removes by the second value uses the new name. `Remove(T1)` is unchanged.
- The sprite pose types moved into the library: `SpritePoseLayers`, `SpritePoseLayer`, `SpritePoseProfile`, `SpritePosePlayer`, `SpritePoseKind`, `SpritePoseDriver` and `SpritePoseSample` are in `Jmodot.Implementation.Visual.Sprite`. A game changes its `using` lines and each saved script path (`res://Jmodot/Implementation/Visual/Sprite/`), and reads the player from the blackboard by `BBDataSig.SpritePosePlayer`.
- The clip speed types (`AnimSpeedProfile`, its set, entries, state and modifiers, `VelocityScaleModifier`, `TimeDecayModifier`) moved to `Jmodot.Implementation.Visual.Animation.Speed`: change `using` lines and saved script paths.
- `FreeDestroyStrategy` moved to `Jmodot.Core.Visual.DestroyStrategies`, beside its base: change `using` lines and saved script paths.
- `VfxArtMarker` moved to `Jmodot.Implementation.Visual`: change `using` lines and saved script paths.
- `SelectedAnimVariantSource` moved to `Jmodot.Implementation.Visual.Animation.Sprite`. `VariantSelector` and `VariantContext` are in `Jmodot.Core.Visual.Animation.Variants`, `CycleVariantSelector` and `RandomVariantSelector` in `Jmodot.Implementation.Visual.Animation.Variants`: change `using` lines and saved script paths. Its seed kind is `SeedKinds.AnimVariant`, so a game that registered `anim_variant` removes its own copy.
