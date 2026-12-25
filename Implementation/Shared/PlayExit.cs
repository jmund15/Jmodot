namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

/// <summary>
/// The one answer to "this node leaves play": it is freed, taken out of the tree for good, or back in its pool. A move
/// in the tree is none of these.
/// </summary>
public static class PlayExit
{
    private static readonly ConditionalWeakTable<Node, List<Watch>> Watches = new();

    private static readonly HashSet<Node> Leaving = new();

    /// <summary>
    /// Calls <paramref name="ended"/> once, when <paramref name="node"/> leaves play. A return to a pool calls it at
    /// once, while the whole body is still in place. A free or a removal calls it on the next idle step, when the node
    /// may be gone, so check a node before reading it. Watchers run in no promised order, and one that throws is logged
    /// as an Error without stopping the others. A watch is for one life: a body taken from its pool again starts with
    /// none.
    /// </summary>
    /// <returns>Ends the watch early. Safe to call again, and after the watch has run.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> or <paramref name="ended"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="node"/> is outside the tree, or inside a body that is leaving play. Such a watch might never end.
    /// </exception>
    public static Action OnLeftPlay(this Node node, Action ended)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(ended);
        if (!node.IsInsideTree())
        {
            throw new InvalidOperationException($"{nameof(OnLeftPlay)}: '{node.Name}' is not inside a scene tree.");
        }
        if (IsLeaving(node))
        {
            throw new InvalidOperationException($"{nameof(OnLeftPlay)}: '{node.Name}' is inside a body that is leaving play.");
        }

        var watch = new Watch(node, ended);
        Watches.GetValue(node, _ => new List<Watch>()).Add(watch);
        watch.StopTreeWatch = node.OnRemovedFromTree(watch.Run);
        return watch.End;
    }

    /// <summary>
    /// A pool calls this on the body it takes back, as the first act of the return. It runs and ends every watch on
    /// <paramref name="body"/> and on every node under it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    public static void LeavePlay(this Node body)
    {
        ArgumentNullException.ThrowIfNull(body);
        // Gathered before any handler runs: a handler may free or take apart the body.
        var ending = new List<Watch>();
        Gather(body, ending);
        if (ending.Count == 0) { return; }

        bool marked = Leaving.Add(body);
        try
        {
            foreach (var watch in ending) { watch.Run(); }
        }
        finally
        {
            if (marked) { Leaving.Remove(body); }
        }
    }

    private static void Gather(Node node, List<Watch> into)
    {
        if (Watches.TryGetValue(node, out var watches)) { into.AddRange(watches); }
        // By index: GetChildren allocates an array for each node, and every pool return walks the whole body.
        var count = node.GetChildCount(includeInternal: true);
        for (var i = 0; i < count; i++) { Gather(node.GetChild(i, includeInternal: true), into); }
    }

    private static bool IsLeaving(Node node)
    {
        if (Leaving.Count == 0) { return false; }
        for (Node? current = node; current != null; current = current.GetParent())
        {
            if (Leaving.Contains(current)) { return true; }
        }
        return false;
    }

    private sealed class Watch
    {
        private readonly Node _node;
        private Action? _ended;

        public Watch(Node node, Action ended)
        {
            _node = node;
            _ended = ended;
        }

        public Action StopTreeWatch { get; set; } = delegate { };

        public void End()
        {
            if (_ended == null) { return; }
            _ended = null;
            StopTreeWatch();
            if (Watches.TryGetValue(_node, out var watches)) { watches.Remove(this); }
        }

        public void Run()
        {
            if (_ended is not { } ended) { return; }
            End();
            try
            {
                ended();
            }
            catch (Exception e)
            {
                JmoLogger.Error(typeof(PlayExit), $"A leave-play handler threw: {e}");
            }
        }
    }
}
