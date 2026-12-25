# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.

- `SafeResourceSaver` is now in the library (`Jmodot.Implementation.Shared`). A game that had its own deletes it, and adds `global using SafeResourceSaver = Jmodot.Implementation.Shared.SafeResourceSaver;` to keep its callers as they are.
- `CodeWarmup`, `ManagedShutdown` and the first-chance exception logger are now in the library, switched by the new `RuntimeHooks` node. A game that wired its own removes that code, puts a `RuntimeHooks` node first in an autoload scene with its namespaces, and calls `RuntimeHooks.Instance?.StartWarmup()` from its first screen. `CodeWarmup.Start` now takes the namespaces to compile and to skip.
