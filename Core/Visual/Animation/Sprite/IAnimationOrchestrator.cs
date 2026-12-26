namespace Jmodot.Core.Visual.Animation.Sprite;

using Godot;

/// <summary>
/// Core abstraction for animation orchestration.
/// Coordinates a base animation name with direction suffixes to produce final animation names.
/// Extends IAnimComponent with direction and base-name awareness.
/// </summary>
/// <remarks>
/// An orchestrator holds a STANDING request — the base name a caller last asked for — and re-resolves
/// it whenever the facing changes, which is how a clip follows a turning body. Ending that clip is
/// therefore two different acts, and callers must pick deliberately:
/// <list type="bullet">
/// <item><see cref="IAnimComponent.StopAnim" /> means "I no longer want this visual": it RETIRES the
/// standing request, so a later facing change resolves nothing and the clip stays down.</item>
/// <item>A clip that ends on its OWN keeps the request, so a later facing change re-resolves it for
/// the new facing and holds its completed pose.</item>
/// </list>
/// Without the first half, a transient overlay cleared by its owner comes straight back on the body's
/// next turn — seeked to its final frame, because nothing was playing.
/// </remarks>
public interface IAnimationOrchestrator : IAnimComponent
{
    /// <summary>
    /// The name last asked for (e.g., "run", "idle"), without any art variant or direction suffix.
    /// </summary>
    StringName BaseAnimName { get; }

    /// <summary>Freezes effective playback without losing speed requests. Unsupported orchestrators do nothing.</summary>
    void SetFrozen(bool frozen) { }

    /// <summary>
    /// True while playback is frozen through <see cref="SetFrozen"/>. Arbitration reads it so a frozen
    /// body keeps the pose it froze; unsupported orchestrators report false.
    /// </summary>
    bool IsFrozen => false;

    /// <summary>
    /// The current animation direction as a world-space vector.
    /// </summary>
    Vector3 CurrentAnimationDirection { get; }

    /// <summary>
    /// Updates the animation direction. Triggers a smooth update to preserve animation time.
    /// </summary>
    void SetDirection(Vector3 direction);

    /// <summary>
    /// Pushes <paramref name="baseName" /> onto the base layer only when it would actually change what
    /// is playing. The correct way to drive the base layer from any caller that does not own it
    /// exclusively.
    /// </summary>
    /// <remarks>
    /// Both halves of the guard are load-bearing. Comparing against <see cref="BaseAnimName" /> rather
    /// than a caller-side mirror matters because any other caller can change the base underneath you —
    /// a fire-and-forget one-shot reports completion immediately and is invisible to a caller tracking
    /// its own last-pushed value, after which that stale mirror suppresses the legitimate reclaim and
    /// strands the one-shot as the permanent base. Checking <see cref="IAnimComponent.IsPlaying" />
    /// matters because <see cref="BaseAnimName" /> carries its field default before anything has ever
    /// played: name-equality alone would suppress the very first push, so nothing emits AnimStarted and
    /// any visibility coordinator gated on that event leaves the body hidden. It also re-drives the base
    /// after a non-looping clip ends and leaves no current animation.
    /// </remarks>
    void StartAnimIfChanged(StringName baseName)
    {
        if (this.IsPlaying() && baseName == this.BaseAnimName) { return; }
        this.StartAnim(baseName);
    }

    /// <summary>
    /// Starts <paramref name="baseName" /> time-scaled so the clip completes in exactly
    /// <paramref name="seconds" />. For a telegraph whose length is dictated by a gameplay window —
    /// a charge step, a wind-up, a channel — rather than by its authored frame rate, so what the
    /// player watches and what the mechanic is counting stay in step.
    /// </summary>
    /// <remarks>
    /// <para>The fit belongs to this clip and ends with it: when the clip finishes or is stopped, or another
    /// clip is asked for. While it holds, <see cref="IAnimComponent.GetSpeedScale" /> answers with the fitted
    /// speed, and a speed given to <see cref="IAnimComponent.SetSpeedScale" /> is kept and not applied, so a
    /// speed writer cannot break the fit; the next clip plays at that speed. A frozen animator stands still
    /// either way.</para>
    /// <para>Fitted once, against the clip this call resolved: a direction change mid-clip keeps the speed,
    /// so directional variants of one base name are assumed to share a length.</para>
    /// <para>Any <paramref name="seconds" /> that is not finite and positive plays the clip at authored tempo.
    /// A base name that resolves to nothing fits nothing.</para>
    /// </remarks>
    void StartAnimOverDuration(StringName baseName, float seconds);

    /// <summary>
    /// Ends the fit of <see cref="StartAnimOverDuration" /> now: the clip goes on from where it is, at the body's own
    /// speed. For a clip that is fitted up to one moment in it, such as the frame a swing lands. Does nothing while no
    /// fit holds, and for an orchestrator that fits nothing.
    /// </summary>
    void EndAnimFit() { }

    /// <summary>
    /// The name that was asked for behind a resolved clip name: the inverse of the art variant and the
    /// direction suffix this orchestrator applies to <see cref="IAnimComponent.AnimStarted"/>. A consumer
    /// that maps on the animation a request NAMED (an anim-mapped sound profile) reads this rather than
    /// the resolved clip, so variant art or a direction set does not orphan an authored key.
    /// </summary>
    /// <remarks>
    /// Identity by default, which is correct for an orchestrator that varies no names. Answers for the
    /// clip named, not the one playing now, so it stays correct for a clip already superseded by the
    /// time a listener handles the event.
    /// </remarks>
    StringName GetBaseAnimName(StringName finalName) => finalName;

    /// <summary>
    /// Checks if an animation exists by base name (will check with current direction suffix applied).
    /// </summary>
    bool HasAnimationBase(StringName baseName);

    /// <summary>
    /// Returns total duration of an animation by base name (with current direction suffix applied).
    /// </summary>
    float GetAnimationLengthBase(StringName baseName);
}
