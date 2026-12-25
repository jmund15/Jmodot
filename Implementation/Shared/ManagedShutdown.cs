namespace Jmodot.Implementation.Shared;

using System;
using System.Runtime;

/// <summary>
/// Keeps the CLR finalizer thread idle while the engine frees its native objects at exit. A wrapper finalized
/// during that teardown hands Godot an object it already freed, and Godot's crash condition kills the process.
/// </summary>
public static class ManagedShutdown
{
    // The first size the runtime accepts wins; shutdown allocates far less than any of them.
    private static readonly long[] NoGCBudgets = { 256L << 20, 64L << 20, 16L << 20 };

    /// <summary>
    /// Runs every pending finalizer while all native objects are still alive, then suspends collection so none can
    /// be queued afterwards. Call once the scene tree has exited and before the engine deletes anything.
    /// Idempotent. Collection stays suspended until the process ends or the budget is spent.
    /// </summary>
    /// <returns>The allocation budget collection is suspended for, in bytes; 0 when the runtime refused every budget, -1 when it was already suspended.</returns>
    public static long QuiesceFinalizers()
    {
        if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) { return -1; }

        // A finalizer that drops another finalizable object leaves it for the next collection to queue, so the
        // second collection is waited on too.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();

        foreach (var budget in NoGCBudgets)
        {
            try
            {
                if (GC.TryStartNoGCRegion(budget)) { return budget; }
            }
            catch (ArgumentOutOfRangeException) { }
        }
        return 0;
    }
}
