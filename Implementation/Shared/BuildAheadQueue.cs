namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Core.Shared;
using Godot;

/// <summary>Work that may be done before it is needed, one piece at a time.</summary>
public interface IBuildAhead
{
    /// <summary>False once nothing more is wanted; the queue then drops the work.</summary>
    bool WantsMore { get; }

    /// <summary>Builds exactly one piece. Called only while <see cref="WantsMore"/> holds.</summary>
    void BuildNext();
}

/// <summary>
/// Builds things before they are needed, a few each frame, so that no one frame pays for them all. Work is served in
/// order, and whoever needs a thing builds what is still missing at that moment, so the queue is only ever an
/// optimization. Work that throws is logged and dropped. It stops while the tree is paused.
/// </summary>
[GlobalClass]
public partial class BuildAheadQueue : Node, ISceneSingleton<BuildAheadQueue>
{
    private static readonly SceneSingletonSlot<BuildAheadQueue> Slot = new();

    private readonly Queue<IBuildAhead> _pending = new();

    /// <summary>
    /// Milliseconds of each frame spent building ahead. One piece is always built, even when it costs more than this; 0
    /// builds exactly one a frame.
    /// </summary>
    [Export(PropertyHint.Range, "0,16,0.1,or_greater")] public float FrameBudgetMs { get; set; } = 2f;

    public static BuildAheadQueue? Instance => Slot.Instance;

    public static string AbsenceRemedy => "Add a BuildAheadQueue node to the autoload scene.";

    public int PendingCount => _pending.Count;

    public override void _EnterTree() => Slot.Claim(this);

    // The waiting work is kept: a moved queue carries on, and a freed one takes it along.
    public override void _ExitTree() => Slot.Release(this);

    /// <exception cref="ArgumentNullException"><paramref name="work"/> is null.</exception>
    public void Request(IBuildAhead work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _pending.Enqueue(work);
    }

    // Written so that a budget that is not a number builds one piece and not all of them.
    public override void _Process(double delta) => BuildFor(FrameBudgetMs > 0f ? FrameBudgetMs : 0.0);

    /// <summary>
    /// Builds for about <paramref name="milliseconds"/> in this frame, and at least one piece, for a caller that is hiding
    /// the game. Returns true once nothing is left to build.
    /// </summary>
    public bool BuildFor(double milliseconds)
    {
        long started = Stopwatch.GetTimestamp();
        while (TryBuildOne())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= milliseconds) { return false; }
        }
        return true;
    }

    private bool TryBuildOne()
    {
        while (_pending.TryPeek(out var work))
        {
            try
            {
                if (work.WantsMore)
                {
                    work.BuildNext();
                    return true;
                }
            }
            catch (Exception e)
            {
                // Left at the head it would throw every frame, and nothing behind it would ever be built.
                JmoLogger.Error(this, $"Build-ahead work threw and was dropped: {e}");
            }
            _pending.Dequeue();
        }
        return false;
    }

    #region Test Helpers
#if TOOLS
    internal static void SetInstanceForTesting(BuildAheadQueue? queue)
    {
        Slot.Reset();
        if (queue != null) { Slot.Claim(queue); }
    }
#endif
    #endregion
}
