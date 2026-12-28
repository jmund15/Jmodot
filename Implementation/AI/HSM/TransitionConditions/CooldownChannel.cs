namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Core.AI.BB;
using Core.Shared.Attributes;
using Godot;
using Implementation.Shared;

/// <summary>
/// One named cooldown, authored once: the blackboard key the ready-at timestamp lives under and the
/// duration an arm buys. Writers call <see cref="Arm(IBlackboard)"/> when the gated event happens; readers (a
/// <see cref="BBCooldownReadyCondition"/>, or any other gate) call <see cref="IsReady"/>.
/// </summary>
/// <remarks>
/// The state is the ENTITY's — a timestamp on its own blackboard — so it survives behavior-tree
/// re-inits, condition re-clones, and state re-entries, none of which a per-instance latch survives.
/// Reference one shared <c>.tres</c> of this from every writer and reader of the same cooldown:
/// the key then has exactly one authored home and cannot be mistyped across surfaces.
/// </remarks>
[GlobalClass, Tool]
public partial class CooldownChannel : Resource
{
    /// <summary>Blackboard key the ready-at timestamp is stored under. Required — a channel with no key gates nothing.</summary>
    [Export, RequiredExport] public StringName ReadyAtKey { get; private set; } = null!;

    /// <summary>Seconds an <see cref="Arm(IBlackboard)"/> blocks for.</summary>
    [Export(PropertyHint.Range, "0.0, 60.0, 0.1, or_greater")]
    public float DurationSeconds { get; private set; } = 3f;

    private bool _validated;

    /// <summary>Starts (or restarts) the cooldown: ready again <see cref="DurationSeconds"/> from now.</summary>
    /// <exception cref="System.ArgumentNullException"><paramref name="bb"/> is null.</exception>
    public void Arm(IBlackboard bb) => this.Arm(bb, this.DurationSeconds);

    /// <summary>
    /// Starts (or restarts) the cooldown for <paramref name="seconds"/>, for a writer that works its own wait out from
    /// <see cref="DurationSeconds"/> and what the entity adds to it.
    /// </summary>
    /// <exception cref="System.ArgumentNullException"><paramref name="bb"/> is null.</exception>
    public void Arm(IBlackboard bb, float seconds)
    {
        System.ArgumentNullException.ThrowIfNull(bb);
        this.ValidateOnce();
        if (!float.IsFinite(seconds) || !(seconds >= 0f))
        {
            JmoLogger.Warning(this, $"[Cooldown] asked to wait {seconds} seconds; arming with 0 instead.");
        }

        // The blackboard holds plain values, so the wait is stored as the moment it ends.
        bb.Set(this.ReadyAtKey, Cooldown.Until(GameClock.NowSeconds, seconds).ReadyAt);
    }

    /// <summary>Whether the cooldown has elapsed. A blackboard never armed is ready.</summary>
    /// <exception cref="System.ArgumentNullException"><paramref name="bb"/> is null.</exception>
    public bool IsReady(IBlackboard bb)
    {
        System.ArgumentNullException.ThrowIfNull(bb);
        this.ValidateOnce();
        if (!bb.TryGet<double>(this.ReadyAtKey, out var readyAt)) { return true; }

        return new Cooldown(readyAt).IsReady(GameClock.NowSeconds);
    }

    // Reflection-backed export validation is too heavy for a per-BT-tick path — validate once per
    // instance; the latch is benign shared state (validation cannot un-pass).
    private void ValidateOnce()
    {
        if (this._validated) { return; }

        this.ValidateRequiredExports();
        this._validated = true;
    }

    #region Test Helpers
#if TOOLS
    internal void SetReadyAtKeyForTest(StringName value) => ReadyAtKey = value;
    internal void SetDurationSecondsForTest(float value) => DurationSeconds = value;
#endif
    #endregion
}
