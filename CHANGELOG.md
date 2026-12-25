# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.


- `IAnimationOrchestrator.StartAnimOverDuration` has no default body any more. A game that implements the interface itself must implement it: the fitted speed belongs to that clip and ends with it. A caller that reset the speed to 1 after a fitted clip can drop the reset.
- `AISteeringProcessor2D` is removed and `AISteeringProcessor3D.ApplyTurnRateLimit` with it: both are `TurnLimit.Apply` in `Jmodot.Implementation.Movement.TurnRate`. Change the call.
- `GrabTargetScorer` and `GrabTargetingConfig` are removed with no replacement. A game that scored grab targets with them keeps its own copy.
