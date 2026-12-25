namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Core.Shared;
using Godot;

/// <summary>Work that may be done before it is needed, one piece at a time.</summary>
public interface IBuildAhead
{
    /// <summary>False once nothing more is wanted; the queue then drops the work, which may be requested again.</summary>
    bool WantsMore { get; }

    /// <summary>Builds exactly one piece. Called only while <see cref="WantsMore"/> holds.</summary>
    void BuildNext();
}

/// <summary>
/// Builds things before they are needed, a few each frame, so that no one frame pays for them all. Work is served in
/// order, and whoever needs a thing builds what is still missing at that moment, so the queue is only ever an
/// optimization. Work that throws is logged and dropped. It stops while the tree is paused, whatever its host's process
/// mode.
/// </summary>
[GlobalClass]
public partial class BuildAheadQueue : Node, ISceneSingleton<BuildAheadQueue>
{
    private static readonly SceneSingletonSlot<BuildAheadQueue> Slot = new();

    private readonly Queue<IBuildAhead> _pending = new();
    private readonly HashSet<IBuildAhead> _waiting = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Milliseconds of each frame spent building ahead. One piece is always built, even when it costs more than this; 0
    /// builds exactly one a frame.
    /// </summary>
    [Export(PropertyHint.Range, "0,16,0.1,or_greater")] public float FrameBudgetMs { get; set; } = 2f;

    public static BuildAheadQueue? Instance => Slot.Instance;

    public static string AbsenceRemedy => "Add a BuildAheadQueue node to the autoload scene.";

    public int PendingCount => _pending.Count;

    public override void _EnterTree()
    {
        ProcessMode = ProcessModeEnum.Pausable;
        Slot.Claim(this);
    }

    // The waiting work is kept: a moved queue carries on, and a freed one takes it along.
    public override void _ExitTree() => Slot.Release(this);

    /// <summary>Puts <paramref name="work"/> at the end of the line. Work that is already waiting keeps its place.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> is null.</exception>
    public void Request(IBuildAhead work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (_waiting.Add(work)) { _pending.Enqueue(work); }
    }

    public override void _Process(double delta) => BuildFor(FrameBudgetMs);

    /// <summary>
    /// Builds for about <paramref name="milliseconds"/> in this frame, and at least one piece, for a caller that is hiding
    /// the game. Returns true once nothing is left to build.
    /// </summary>
    public bool BuildFor(double milliseconds)
    {
        long started = Stopwatch.GetTimestamp();
        while (TryBuildOne())
        {
            // Written so that a budget that is not a number builds one piece and not all of them.
            if (!(Stopwatch.GetElapsedTime(started).TotalMilliseconds < milliseconds)) { return false; }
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
            _waiting.Remove(_pending.Dequeue());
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
