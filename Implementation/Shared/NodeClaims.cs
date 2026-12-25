namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Values that last until their owner lets go or leaves play (<see cref="PlayExit"/>). All of them end when the host
/// leaves play, so there is no reset to call.
/// </summary>
/// <typeparam name="T">What each owner holds.</typeparam>
public sealed class NodeClaims<T>
{
    private readonly Node _host;
    private readonly Dictionary<Node, T> _values = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Node, Action> _stopWatches = new(ReferenceEqualityComparer.Instance);
    private Action? _stopHostWatch;

    /// <param name="host">The node the values apply to: the one that is protected, paused or slowed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public NodeClaims(Node host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <summary>
    /// Raised after each real change: a new hold, a new value, a release, or the holds ending with a host that left
    /// play. Not raised once the host is freed.
    /// </summary>
    public event Action Changed = delegate { };

    public int Count => _values.Count;

    /// <summary>The held values; a loop over them allocates nothing. A freed owner's value stays until the next idle
    /// step.</summary>
    public Dictionary<Node, T>.ValueCollection Values => _values.Values;

    /// <summary>Who holds, for a debug line. A freed owner is left out.</summary>
    public IEnumerable<Node> Owners => _values.Keys.Where(GodotObject.IsInstanceValid);

    public bool TryGet(Node owner, out T value)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return _values.TryGetValue(owner, out value!);
    }

    /// <summary>
    /// Holds <paramref name="value"/> for <paramref name="owner"/> until it releases or leaves play. A second hold by
    /// one owner replaces its value.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The owner or the host is outside the tree, or inside a body that is leaving play, so the hold might never end.
    /// </exception>
    public void Hold(Node owner, T value)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (_values.TryGetValue(owner, out var held))
        {
            if (EqualityComparer<T>.Default.Equals(held, value)) { return; }
            _values[owner] = value;
            Changed();
            return;
        }

        // The host is watched only while something is held: a watch lasts one life of a pooled body.
        Action? newHostWatch = _stopHostWatch == null ? _host.OnLeftPlay(EndAll) : null;
        try
        {
            _stopWatches[owner] = owner.OnLeftPlay(() => Release(owner));
        }
        catch
        {
            newHostWatch?.Invoke();
            throw;
        }
        _values[owner] = value;
        _stopHostWatch ??= newHostWatch;
        Changed();
    }

    /// <returns>False when <paramref name="owner"/> held nothing.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is null.</exception>
    public bool Release(Node owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!_stopWatches.Remove(owner, out var stopWatch)) { return false; }

        _values.Remove(owner);
        stopWatch();
        if (_values.Count == 0) { StopHostWatch(); }
        RaiseChanged();
        return true;
    }

    private void EndAll()
    {
        _stopHostWatch = null;
        if (_values.Count == 0) { return; }

        var ended = _stopWatches.Values.ToList();
        _stopWatches.Clear();
        _values.Clear();
        foreach (var stopWatch in ended) { stopWatch(); }
        RaiseChanged();
    }

    private void StopHostWatch()
    {
        _stopHostWatch?.Invoke();
        _stopHostWatch = null;
    }

    private void RaiseChanged()
    {
        if (GodotObject.IsInstanceValid(_host)) { Changed(); }
    }
}
