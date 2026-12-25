# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.

- Jmodot.props (new): a game writes `<Import Project="Jmodot/Jmodot.props" />` below the PropertyGroup of its project file and removes the lines it replaces (LangVersion, Nullable, CopyLocalLockFileAssemblies, the Tracy-CSharp package, the Jmodot\obj exclude). Debug drawing now compiles only with JMODOT_DEBUG_DRAW, which the props define when addons/debug_draw_3d is in the project.
