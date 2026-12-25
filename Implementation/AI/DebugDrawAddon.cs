namespace Jmodot.Implementation.AI;

using Godot;
using Jmodot.Implementation.Shared;

/// <summary>Whether the in-world debug overlays can draw: the debug_draw_3d addon is in the project.</summary>
internal static class DebugDrawAddon
{
    /// <summary>True when the overlays can draw. Otherwise warns, naming <paramref name="asker"/>, and answers false:
    /// the caller then switches itself off.</summary>
    public static bool Require(Node asker)
    {
        bool present = false;
#if JMODOT_DEBUG_DRAW
        present = true;
#endif
#if TOOLS
        present &= !HiddenForTest;
#endif
        if (present) { return true; }

        JmoLogger.Warning(asker,
            $"{asker.GetType().Name} is switched on but needs the debug_draw_3d addon; it draws nothing.");
        return false;
    }

    #region Test Helpers
#if TOOLS
    internal static bool HiddenForTest { get; set; }
#endif
    #endregion
}
