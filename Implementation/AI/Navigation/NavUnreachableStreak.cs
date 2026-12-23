namespace Jmodot.Implementation.AI.Navigation;

using System;

/// <summary>
/// Counts consecutive <see cref="NavReqPathResponse.Unreachable"/> answers for one destination, so a
/// navigated task or goal can give up on a target the navmesh will never accept instead of holding its status
/// at Running forever. Every other answer clears the streak: a success, a deduped request, and a
/// request that arrived before the map was ready all say nothing about reachability.
/// One instance per agent.
/// </summary>
public sealed class NavUnreachableStreak
{
    private readonly int _limit;
    private int _consecutive;

    /// <summary>Trips after <paramref name="limit"/> consecutive unreachable responses; a limit below 1 is clamped to 1.</summary>
    public NavUnreachableStreak(int limit) => this._limit = Math.Max(1, limit);

    /// <summary>Records one response; true once the destination has been unreachable for the whole
    /// configured limit of consecutive requests.</summary>
    public bool Record(NavReqPathResponse response)
    {
        if (response != NavReqPathResponse.Unreachable)
        {
            this._consecutive = 0;
            return false;
        }

        this._consecutive++;
        return this._consecutive >= this._limit;
    }
}
