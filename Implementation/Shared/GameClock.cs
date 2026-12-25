namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using Core.Shared;
using Godot;

/// <summary>
/// The game-time source. It accumulates the physics delta, so game time is scaled by
/// <see cref="Engine.TimeScale"/> and stops while the tree is paused; the wall clock
/// (<see cref="Time.GetTicksMsec"/>) stays for telemetry and profiling only.
/// </summary>
/// <remarks>
/// The consuming project hosts exactly one instance in its always-present tree and reads it through
/// <see cref="Current"/>; the instance publishes itself on enter and clears on exit. On entering the tree the
/// clock makes itself pausable, whatever its host's process mode, and takes the lowest physics priority, so it
/// advances before every other physics reader and all readers in one tick see the same time. A read with no
/// instance throws rather than falling back to the wall clock.
/// </remarks>
public partial class GameClock : Node, ISceneSingleton<GameClock>
{
    private static readonly SceneSingletonSlot<GameClock> Slot = new();

    /// <summary>The live clock, or null before the hosting tree has entered.</summary>
    public static GameClock? Current => Slot.Instance;

    static GameClock? ISceneSingleton<GameClock>.Instance => Slot.Instance;

    public static string AbsenceRemedy => "Add a GameClock node to the autoload scene.";

    /// <summary>Game time in seconds accumulated by this clock since it was created.</summary>
    public double Seconds { get; private set; }

    /// <summary>Game time in seconds on the live clock. Throws <see cref="InvalidOperationException"/> when no clock is hosted.</summary>
    public static double NowSeconds => Required().Seconds;

    // A remainder below this fraction of a tick is rounding: 1/60 s is inexact in binary, and a float [Export] widens to a
    // value just above its tick multiple, so without it a 0.2 s timer would count 13 ticks instead of 12.
    private const double TickRemainderTolerance = 1e-3;

    private static readonly List<PendingTimer> PendingTimers = new();

    private static GameClock? _timerDriver;

    /// <summary>
    /// Creates a gameplay timer on <paramref name="owner"/>'s tree that pauses with the tree, follows
    /// <see cref="Engine.TimeScale"/> and ticks on the physics step, so its duration is game time. It times out on the
    /// first counted physics tick at which at least <paramref name="seconds"/> of game time has elapsed. A timer created
    /// inside a physics tick counts every later tick. A timer created outside one does not count the ticks the engine runs
    /// in the same process frame, because those were already due when it was created.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="owner"/> is not inside a scene tree, or no clock is ticking in the tree.</exception>
    public static SceneTreeTimer CreateTimer(Node owner, double seconds)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!owner.IsInsideTree())
        {
            throw new InvalidOperationException($"{nameof(GameClock)}.{nameof(CreateTimer)}: owner '{owner.Name}' is not inside a scene tree.");
        }
        if (_timerDriver == null)
        {
            throw new InvalidOperationException(
                $"{nameof(GameClock)}.{nameof(CreateTimer)}: no {nameof(GameClock)} is ticking in the scene tree to drive the timer.");
        }
        // Godot decrements a timer created earlier in this tick's physics pass during that same tick; one scaled tick of
        // headroom keeps it from firing before the clock takes over on the next tick.
        double headroom = Math.Max(1.0, Engine.TimeScale) / Engine.PhysicsTicksPerSecond;
        var timer = owner.GetTree().CreateTimer(seconds + headroom, processAlways: false, processInPhysics: true);
        ulong? dueFrame = Engine.IsInPhysicsFrame() ? null : Engine.GetProcessFrames();
        PendingTimers.Add(new PendingTimer(timer, seconds, Engine.GetPhysicsFrames(), dueFrame));
        return timer;
    }

    /// <summary>
    /// The one-off delay: runs <paramref name="action"/> once, after <paramref name="seconds"/> of game time, timed as
    /// <see cref="CreateTimer"/> times it. It never runs for an owner that has left play (<see cref="PlayExit"/>), so
    /// the action needs no guard of its own. A named timer that lives on a node and is restarted or retimed is
    /// <see cref="AddPhysicsTimer"/>'s case.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> or <paramref name="action"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is not a finite number.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="owner"/> is outside the tree or inside a body that is leaving play, or no clock is ticking.
    /// </exception>
    public static DelayHandle After(Node owner, double seconds, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "A delay is a finite number of seconds.");
        }

        var timer = CreateTimer(owner, seconds);
        var delay = new DelayHandle(owner, action);
        timer.Timeout += delay.Fire;
        return delay;
    }

    /// <summary>
    /// Returns the <see cref="Timer"/> child of <paramref name="parent"/> named <paramref name="name"/>, creating and adding
    /// it when absent, and sets it to count physics ticks, so its duration follows game time at any frame rate. Every
    /// node <see cref="Timer"/> gameplay uses goes through here; do not set <c>ProcessCallback</c> by hand. It is not
    /// started. <paramref name="waitTime"/> is applied when given, otherwise a scene-authored value is kept. This is the
    /// timer that lives on a node and is restarted or retimed; a one-off delay is <see cref="After"/>'s case.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="parent"/> or <paramref name="name"/> is null.</exception>
    public static Timer AddPhysicsTimer(Node parent, string name, bool oneShot, double? waitTime = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(name);
        var timer = parent.GetNodeOrNull<Timer>(name);
        if (timer != null && timer.IsQueuedForDeletion())
        {
            parent.RemoveChild(timer);
            timer = null;
        }
        if (timer == null)
        {
            timer = new Timer { Name = name };
            parent.AddChild(timer);
        }
        timer.OneShot = oneShot;
        timer.ProcessCallback = Timer.TimerProcessCallback.Physics;
        if (waitTime is double seconds) { timer.WaitTime = seconds; }
        return timer;
    }

    // Runs before this tick's timer pass: an expired timer gets zero time left so the pass fires it, and a running one gets
    // exactly one tick more than its remainder so the pass leaves it at that remainder.
    private static void AdvanceTimers(double delta)
    {
        for (int i = 0; i < PendingTimers.Count; i++)
        {
            var pending = PendingTimers[i];
            if (pending.Counts(Engine.GetPhysicsFrames(), Engine.GetProcessFrames())) { pending.Remaining -= delta; }
            if (pending.Remaining <= delta * TickRemainderTolerance)
            {
                pending.Timer.TimeLeft = 0;
                PendingTimers.RemoveAt(i--);
            }
            else
            {
                pending.Timer.TimeLeft = pending.Remaining + delta;
            }
        }
    }

    private static GameClock Required()
        => Current ?? throw new InvalidOperationException(
            $"No {nameof(GameClock)} is current: register a {nameof(GameClock)} node in the scene tree before gameplay reads time.");

    /// <summary>Publishes this clock as <see cref="Current"/>; a second live clock is refused and frees itself.</summary>
    public override void _EnterTree()
    {
        if (!Slot.Claim(this))
        {
            ProcessMode = ProcessModeEnum.Disabled;
            QueueFree();
            return;
        }
        _timerDriver = this;
        ProcessMode = ProcessModeEnum.Pausable;
        // Lowest priority: a reader that runs earlier in the tick would see the previous tick's time.
        ProcessPhysicsPriority = int.MinValue;
    }

    /// <summary>Clears <see cref="Current"/> only when this clock is the current one.</summary>
    public override void _ExitTree()
    {
        Slot.Release(this);
        if (_timerDriver == this)
        {
            _timerDriver = null;
            PendingTimers.Clear();
        }
    }

    /// <summary>Advances <see cref="Seconds"/> and every pending timer by the scaled physics delta; a paused tree skips it.</summary>
    public override void _PhysicsProcess(double delta)
    {
        Seconds += delta;
        if (_timerDriver == this) { AdvanceTimers(delta); }
    }

    private sealed class PendingTimer
    {
        private readonly ulong _createdTick;
        private readonly ulong? _dueFrame;

        public PendingTimer(SceneTreeTimer timer, double remaining, ulong createdTick, ulong? dueFrame)
        {
            Timer = timer;
            Remaining = remaining;
            _createdTick = createdTick;
            _dueFrame = dueFrame;
        }

        public SceneTreeTimer Timer { get; }

        public double Remaining { get; set; }

        public bool Counts(ulong tick, ulong processFrame) => tick > _createdTick && processFrame != _dueFrame;
    }

    #region Test Helpers
#if TOOLS
    internal static void SetCurrentForTesting(GameClock? clock)
    {
        Slot.Reset();
        if (clock != null) { Slot.Claim(clock); }
    }

    internal void SetSecondsForTesting(double seconds) => Seconds = seconds;

    internal void AdvanceForTesting(double seconds) => Seconds += seconds;
#endif
    #endregion
}
