namespace Jmodot.Implementation.Shared;

using System;

/// <summary>
/// A wait on game time, held as the one moment it ends. It never changes: whoever starts a wait stores a new value,
/// so a copy is never the one that got armed. The default is ready.
/// </summary>
/// <remarks>
/// Every <c>now</c> is <see cref="GameClock.NowSeconds"/>: game time stands still in a pause, so the wait does too.
/// </remarks>
public readonly record struct Cooldown(double ReadyAt)
{
    /// <summary>A wait of <paramref name="seconds"/> from <paramref name="now"/>. A negative or non-finite length is
    /// no wait.</summary>
    public static Cooldown Until(double now, double seconds) => new(now + Length(seconds));

    /// <summary>Whether the wait is over at <paramref name="now"/>.</summary>
    public bool IsReady(double now) => now >= ReadyAt;

    /// <summary>Seconds still to wait at <paramref name="now"/>, never below zero.</summary>
    public double Left(double now) => Math.Max(0d, ReadyAt - now);

    /// <summary>This wait ending <paramref name="seconds"/> sooner. A negative or non-finite length changes nothing.</summary>
    public Cooldown Shortened(double seconds) => new(ReadyAt - Length(seconds));

    private static double Length(double seconds) => double.IsFinite(seconds) && seconds > 0d ? seconds : 0d;
}
