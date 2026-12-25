namespace Jmodot.Implementation.AI.Navigation;

using System.Collections.Generic;
using Core.AI.BB;
using Godot;
using Implementation.AI.BB;
using Shared;

/// <summary>
/// Remembers which candidates one agent can path to, so a sensor may check every candidate each frame. An answer holds for
/// up to <see cref="RefreshSeconds"/> of game time, whatever moves meanwhile: the agent, the candidate or the mesh. Each
/// candidate falls due on a beat of its own, so candidates seen on one tick are not all asked about again on one tick. An
/// agent with no navigator reaches everything. One instance per agent; call <see cref="Bind"/> first and
/// <see cref="Forget"/> when a candidate leaves.
/// </summary>
public sealed class NavReachCache
{
    /// <summary>The time between two beats of one candidate, in seconds. It is the longest a sensor lags behind a change, and it caps the cost
    /// at one <see cref="AINavigator3D.CanPathTo"/> per candidate in that time.</summary>
    public const double RefreshSeconds = 0.25;

    private const int Beats = 15;

    private readonly record struct Answer(double ExpiresAt, bool Reachable);

    private readonly Dictionary<ulong, Answer> _answers = new();
    private int _firstAnswers;
    private IBlackboard? _bb;
    private AINavigator3D? _navigator;

    /// <summary>Names the blackboard the agent's navigator is published on. The navigator may be published later.</summary>
    public void Bind(IBlackboard bb)
    {
        this._bb = bb;
        this._navigator = null;
        this._answers.Clear();
    }

    /// <summary>Whether the agent can path to <paramref name="candidate"/>, which must be inside the tree when the agent has a navigator.</summary>
    public bool CanReach(Node3D candidate)
    {
        if (this._navigator == null && this._bb?.TryGet(BBDataSig.AINavComp, out this._navigator) != true) { return true; }
        if (!GodotObject.IsInstanceValid(this._navigator)) { return true; }

        ulong id = candidate.GetInstanceId();
        double now = GameClock.NowSeconds;
        bool isKnown = this._answers.TryGetValue(id, out var known);
        if (isKnown && now < known.ExpiresAt) { return known.Reachable; }

        bool reachable = this._navigator!.CanPathTo(candidate.GlobalPosition);
        // An answer asked for late still ends on the candidate's own beat. Dated from now, candidates that once fell due on
        // one tick would stay together for good.
        double intoBeat = isKnown
            ? (now - known.ExpiresAt) % RefreshSeconds
            : RefreshSeconds * (this._firstAnswers++ % Beats) / Beats;
        this._answers[id] = new Answer(now + RefreshSeconds - intoBeat, reachable);
        return reachable;
    }

    public void Forget(ulong candidateId) => this._answers.Remove(candidateId);

    public void Clear() => this._answers.Clear();
}
