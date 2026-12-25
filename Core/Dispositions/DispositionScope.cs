namespace Jmodot.Core.Dispositions;

using Jmodot.Implementation.Shared;

/// <summary>
///     The one slot holding the scope now in force. A scope enters before its descendants ready and exits
///     when it leaves the tree. A reader takes it from here, which also serves a node spawned outside the
///     scope's subtree.
/// </summary>
public static class DispositionScope
{
    public static IDispositionScope? Active { get; private set; }

    /// <summary>Claims the slot for <paramref name="scope" />. A second claim while another scope holds it
    /// warns and takes over — the newest scope owns the slot.</summary>
    public static void Enter(IDispositionScope scope)
    {
        if (Active != null && !ReferenceEquals(Active, scope))
        {
            JmoLogger.Warning(typeof(DispositionScope),
                $"[Dispositions] Disposition scope '{Active.GetType().Name}' was still active when '{scope.GetType().Name}' entered; the newest scope takes over.");
        }
        Active = scope;
    }

    /// <summary>Releases the slot, but only for its owner: an <c>Exit</c> from a scope that does not hold
    /// the slot warns and changes nothing, so a stale teardown cannot clear a live scope.</summary>
    public static void Exit(IDispositionScope scope)
    {
        if (ReferenceEquals(Active, scope))
        {
            Active = null;
            return;
        }
        JmoLogger.Warning(typeof(DispositionScope),
            $"[Dispositions] Disposition scope '{scope.GetType().Name}' tried to exit but '{Active?.GetType().Name ?? "none"}' holds the slot; ignored.");
    }
}
