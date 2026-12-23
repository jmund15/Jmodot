namespace Jmodot.Implementation.AI.Navigation;

using System.Collections.Generic;
using Core.AI.BB;
using Godot;
using Implementation.AI.BB;

/// <summary>
/// Remembers which candidates one agent can path to, so a sensor may check every candidate each frame. The navigator is
/// asked again only when a candidate has moved or the nav map has changed. An agent with no navigator reaches everything.
/// One instance per agent; call <see cref="Bind"/> first and <see cref="Forget"/> when a candidate leaves.
/// </summary>
public sealed class NavReachCache
{
    private readonly record struct Answer(Vector3 Position, uint MapIteration, bool Reachable);

    private readonly Dictionary<ulong, Answer> _answers = new();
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
        Vector3 position = candidate.GlobalPosition;
        uint iteration = this._navigator!.MapIteration;
        if (this._answers.TryGetValue(id, out var known)
            && known.MapIteration == iteration && known.Position.IsEqualApprox(position))
        {
            return known.Reachable;
        }

        bool reachable = this._navigator.CanPathTo(position);
        this._answers[id] = new Answer(position, iteration, reachable);
        return reachable;
    }

    public void Forget(ulong candidateId) => this._answers.Remove(candidateId);

    public void Clear() => this._answers.Clear();
}
