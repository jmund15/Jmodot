# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.

- The damage chart is in the library. `EffectivenessChart`, `EffectivenessEntry`, `EffectivenessCellKind`, `EffectivenessResolver`, `EffectivenessDiagnostics`, `EffectivenessTier`, `EffectivenessTierMapper`, `ICategoryWeightProvider` and `IdentityChannels` are now in `Jmodot.Core.Combat.Effectiveness`, and `CategoryPairMatcher` is in `Jmodot.Core.Identification`. A game that had its own copy deletes it, adds `global using Jmodot.Core.Combat.Effectiveness;`, and points its chart file's two script paths at `res://Jmodot/Core/Combat/Effectiveness/`.
- The weight math `EffectivenessWeights.FromStrength` and `ResolveWeights` is now `CategoryWeights.FromStrength` and `ResolveWeights`.
- The effectiveness dashboard panel and `EffectivenessGridModel` are in `Jmodot.Tools.EffectivenessDashboard`. The game's plug-in creates the panel with two functions: the chart's path, and the categories to show. `EffectivenessGridModel.LoadAxisRoster` is gone: the game lists its own categories.
- `BehaviorTree` no longer ticks itself. Its `_Process` and `_PhysicsProcess` overrides are now `Frame(delta)` and `Tick(delta)`, which the `BTState` above it calls; a game that runs a tree without a `BTState` calls both. A tree now takes its first step on the tick after its state is entered.
- `BehaviorAlterationProfile.OnSuppressionProcess` is called on the physics tick, not on the frame.
