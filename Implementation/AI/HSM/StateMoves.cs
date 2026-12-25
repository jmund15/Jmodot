namespace Jmodot.Implementation.AI.HSM;

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Core.AI.HSM;
using Shared;

/// <summary>One move a running state may make: the rule that decides it and the state it leads to.</summary>
/// <param name="Rule">A sibling's <see cref="StateEntryRule"/>, or the running state's own <see cref="StateTransition"/>.</param>
/// <param name="Target">The state the move leads to. For an entry rule, the state that owns the rule.</param>
/// <param name="Propagates">Whether a compound that does not hold the target hands the move up.</param>
public readonly record struct StateMove(MoveRule Rule, State Target, bool Propagates);

/// <summary>
/// The moves a state may make, in the order they are asked, read from the scene alone. The state machine asks this
/// list while it runs; the editor and tests read the same list without running anything.
/// </summary>
public static class StateMoves
{
    /// <summary>
    /// The entry rules of <paramref name="state"/>'s siblings in scene-tree order, then its own transitions. Its own
    /// entry rules appear only where they restart it. An empty slot, a rule with no conditions and a transition
    /// whose path finds no state are left out, because none of them can happen.
    /// </summary>
    public static List<StateMove> For(State state)
    {
        var moves = Entries(state).ToList();
        foreach (var transition in state.Routes)
        {
            if (transition.Conditions.Count > 0 && transition.TargetStatePath is { } path && state.GetNodeOrNull<State>(path) is { } target)
            {
                moves.Add(new StateMove(transition, target, transition.CanPropagateUp));
            }
        }
        return moves;
    }

    /// <summary>
    /// The states that can take over while <paramref name="state"/> runs, its parents' siblings included, and those
    /// whose every rule its guard stops. For a compound the answer leaves out the guard of whichever inner state is
    /// running, which only the running machine knows.
    /// </summary>
    public static (List<State> Takers, List<State> Stopped) Takeovers(State state)
    {
        var entries = EntriesAgainstGuard(state).ToLookup(entry => entry.Beats, entry => entry.Move.Target);
        var takers = entries[true].Distinct().ToList();
        return (takers, entries[false].Distinct().Except(takers).ToList());
    }

    /// <summary>Each entry rule <see cref="Takeovers"/> weighs, and whether it beats the guard it meets.</summary>
    internal static IEnumerable<(StateMove Move, bool Beats)> EntriesAgainstGuard(State state)
    {
        var inner = StateGuard.Open;
        for (State? level = state; level != null; level = level.GetParent() as State)
        {
            var inForce = Higher(inner, level.Guard);
            foreach (var move in Entries(level))
            {
                yield return (move, ((StateEntryRule)move.Rule).Beats(move.Target == level ? inner : inForce));
            }
            inner = inForce;
        }
    }

    /// <summary>
    /// Whether anything set up in the scene can bring the machine into <paramref name="state"/>. One of these must
    /// hold: its compound starts in it, it has an entry rule, another state has a transition to it, or a node of the
    /// machine names it in a field, such as a <see cref="BTState"/>'s On Success Go To. True outside a compound.
    /// </summary>
    public static bool CanBeEntered(State state)
    {
        if (state.GetParent() is not CompoundState compound) { return true; }
        if (compound.FindStartState() == state) { return true; }
        if (state.EntryRules.Any(rule => rule != null && rule.Conditions.Count > 0)) { return true; }

        State machine = compound;
        while (machine.GetParent() is State above) { machine = above; }
        return machine.FindChildren("*", owned: false).Prepend(machine)
            .Any(node => node != state && !state.IsAncestorOf(node) && LeadsTo(node, state));
    }

    private static bool LeadsTo(Node node, State target)
        => (node is State from && from.Routes.Any(route =>
               route.Conditions.Count > 0 && from.GetNodeOrNull(route.TargetStatePath) == target))
           || ExportMembers.Of(node.GetType()).Any(member =>
               typeof(State).IsAssignableFrom(member.ValueType) && ReferenceEquals(member.GetValue(node), target));

    /// <summary>The two lists of <see cref="Takeovers"/> as the sentence the inspector shows.</summary>
    public static string Describe(State state)
    {
        var (takers, stopped) = Takeovers(state);
        var line = takers.Count > 0 ? $"Taken over by: {Names(takers)}." : "Taken over by: nothing.";
        return stopped.Count > 0 ? $"{line} Stopped by the guard: {Names(stopped)}." : line;
    }

    internal static StateGuard Higher(StateGuard a, StateGuard b) => a > b ? a : b;

    private static IEnumerable<StateMove> Entries(State state)
    {
        if (state.GetParent() is not CompoundState compound) { yield break; }

        foreach (var sibling in compound.GetChildren().OfType<State>())
        {
            foreach (var rule in sibling.EntryRules)
            {
                if (rule == null || rule.Conditions.Count == 0) { continue; }
                if (sibling == state && !rule.Restarts) { continue; }
                yield return new StateMove(rule, sibling, false);
            }
        }
    }

    private static string Names(IEnumerable<State> states) => string.Join(", ", states.Select(ShortName));

    private static string ShortName(State state)
    {
        var name = state.Name.ToString();
        if (name.Length > "State".Length) { name = name.TrimSuffix("State"); }
        return Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ");
    }
}
