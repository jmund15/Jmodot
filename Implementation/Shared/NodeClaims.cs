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
    private readonly Dictionary<Node, Claim> _claims = new(ReferenceEqualityComparer.Instance);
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

    public int Count => _claims.Count;

    /// <summary>The held values. A freed owner's value stays until the next idle step.</summary>
    public IEnumerable<T> Values => _claims.Values.Select(claim => claim.Value);

    /// <summary>Who holds, for a debug line. A freed owner is left out.</summary>
    public IEnumerable<Node> Owners => _claims.Keys.Where(GodotObject.IsInstanceValid);

    public bool TryGet(Node owner, out T value)
    {
        ArgumentNullException.ThrowIfNull(owner);
        bool held = _claims.TryGetValue(owner, out var claim);
        value = held ? claim!.Value : default!;
        return held;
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
        if (_claims.TryGetValue(owner, out var held))
        {
            if (EqualityComparer<T>.Default.Equals(held.Value, value)) { return; }
            held.Value = value;
            Changed();
            return;
        }

        // The host is watched only while something is held: a watch lasts one life of a pooled body.
        Action? newHostWatch = _stopHostWatch == null ? _host.OnLeftPlay(EndAll) : null;
        try
        {
            _claims[owner] = new Claim(value, owner.OnLeftPlay(() => Release(owner)));
        }
        catch
        {
            newHostWatch?.Invoke();
            throw;
        }
        _stopHostWatch ??= newHostWatch;
        Changed();
    }

    /// <returns>False when <paramref name="owner"/> held nothing.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is null.</exception>
    public bool Release(Node owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!_claims.Remove(owner, out var claim)) { return false; }

        claim.StopWatch();
        if (_claims.Count == 0) { StopHostWatch(); }
        RaiseChanged();
        return true;
    }

    private void EndAll()
    {
        _stopHostWatch = null;
        if (_claims.Count == 0) { return; }

        var ended = _claims.Values.ToList();
        _claims.Clear();
        foreach (var claim in ended) { claim.StopWatch(); }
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

    private sealed class Claim
    {
        public Claim(T value, Action stopWatch)
        {
            Value = value;
            StopWatch = stopWatch;
        }

        public T Value { get; set; }

        public Action StopWatch { get; }
    }
}
