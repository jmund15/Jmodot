namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Core.Pooling;
using Godot;

/// <summary>
/// Nodes built ahead of need and used again. A parked node sits under the pool, disabled and hidden, so it costs no
/// frame time and is out of the physics world. Take one, place it, then <see cref="PooledNode.Wake"/> it; give it back
/// with <see cref="Return"/> where it would have been freed. It serves 2D and 3D alike: placing is the caller's.
/// </summary>
/// <typeparam name="TKey">What tells one kind of node from another.</typeparam>
/// <typeparam name="TNode">The root type of the pooled nodes.</typeparam>
public sealed class NodePool<TKey, TNode>
    where TKey : notnull
    where TNode : Node
{
    private readonly Node _owner;
    private readonly Func<TKey, TNode> _build;
    private readonly int _maxIdle;
    private readonly Action<TNode> _attach;
    private readonly Dictionary<TKey, Stock> _stocks = new();
    private readonly ConditionalWeakTable<TNode, Ticket> _tickets = new();
    private int _generation;

    /// <param name="owner">The pool builds ahead only while this node is in the tree.</param>
    /// <param name="build">Makes one node of a kind, outside the tree.</param>
    /// <param name="maxIdle">The most nodes of one kind that are ever parked.</param>
    /// <param name="attach">Adds a node to the tree where it is to be parked; under <paramref name="owner"/> when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> or <paramref name="build"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxIdle"/> is below 0.</exception>
    public NodePool(Node owner, Func<TKey, TNode> build, int maxIdle, Action<TNode>? attach = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentOutOfRangeException.ThrowIfNegative(maxIdle);
        _owner = owner;
        _build = build;
        _maxIdle = maxIdle;
        _attach = attach ?? (node => owner.AddChild(node));
    }

    /// <summary>
    /// Keeps <paramref name="count"/> more of a kind ready until <paramref name="asker"/> leaves play. Requests add up,
    /// also those of one asker, up to the idle cap. They are built by the <see cref="BuildAheadQueue"/>; with none in the
    /// tree, each node is built when it is taken.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="asker"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is below 1.</exception>
    /// <exception cref="InvalidOperationException">The asker or the owner is outside the tree.</exception>
    public void Expect(TKey key, int count, Node asker)
    {
        ArgumentNullException.ThrowIfNull(asker);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var stock = StockFor(key);
        stock.Askers.TryGet(asker, out int already);
        stock.Askers.Hold(asker, already + count);
        stock.Refill();
    }

    /// <summary>A parked node, built now when none is ready.</summary>
    public TNode Take(TKey key)
    {
        if (TryTake(key) is { } ready) { return ready; }

        var node = Build(key);
        _tickets.AddOrUpdate(node, new Ticket(key, _generation) { State = State.Out });
        return node;
    }

    /// <summary>A parked node, or null when none is ready.</summary>
    public TNode? TryTake(TKey key)
    {
        if (!_stocks.TryGetValue(key, out var stock)) { return null; }

        while (stock.Parked.TryPop(out var node))
        {
            if (!GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) { continue; }

            if (_tickets.TryGetValue(node, out var ticket)) { ticket.State = State.Out; }
            stock.Refill();
            return node;
        }
        stock.Refill();
        return null;
    }

    /// <summary>
    /// Gives a node back, on the next idle step, as <see cref="Node.QueueFree"/> would free it. The node first leaves play
    /// (<see cref="PlayExit"/>) while it is still whole, then moves to the pool, then every
    /// <see cref="IPoolResetable"/> under it is reset, and the node itself last. A node the pool cannot keep is freed:
    /// the pool is full, was cleared since the node was taken, or never made it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is null.</exception>
    public void Return(TNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) { return; }

        if (!_tickets.TryGetValue(node, out var ticket))
        {
            node.QueueFree();
            return;
        }
        if (ticket.State != State.Out)
        {
            JmoLogger.Error(node, $"'{node.Name}' was returned twice to its pool.");
            return;
        }

        ticket.State = State.Returning;
        Callable.From(() => Park(node, ticket)).CallDeferred();
    }

    /// <summary>Frees what is parked and forgets every request. A node taken before this is freed when it comes back.</summary>
    public void Clear()
    {
        _generation++;
        foreach (var stock in _stocks.Values) { stock.Drop(); }
        _stocks.Clear();
    }

    private Stock StockFor(TKey key)
    {
        if (!_stocks.TryGetValue(key, out var stock))
        {
            stock = new Stock(this, key);
            _stocks[key] = stock;
        }
        return stock;
    }

    private TNode Build(TKey key)
    {
        var node = _build(key);
        PooledNode.Park(node);
        _attach(node);
        // Its _Ready may have switched it on or shown it.
        PooledNode.Park(node);
        return node;
    }

    private void Park(TNode node, Ticket ticket)
    {
        if (!GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) { return; }

        node.LeavePlay();
        if (!GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) { return; }

        bool wanted = ticket.Generation == _generation && GodotObject.IsInstanceValid(_owner) && _owner.IsInsideTree();
        var stock = wanted ? StockFor(ticket.Key) : null;
        if (stock == null || stock.Parked.Count >= _maxIdle)
        {
            node.QueueFree();
            return;
        }

        try
        {
            // Parked before it moves, so that it never stands active in the physics world under the pool.
            PooledNode.Park(node);
            node.GetParent()?.RemoveChild(node);
            _attach(node);
            foreach (var part in node.GetChildrenOfInterface<IPoolResetable>(includeSubChildren: true)) { part.OnPoolReset(); }
            (node as IPoolResetable)?.OnPoolReset();
        }
        catch (Exception e)
        {
            // A half-reset node must not be handed out again.
            JmoLogger.Error(node, $"'{node.Name}' could not be reset for its pool and is freed: {e}");
            node.QueueFree();
            return;
        }

        PooledNode.Park(node);
        ticket.State = State.Parked;
        stock.Parked.Push(node);
    }

    private enum State
    {
        Out,
        Returning,
        Parked,
    }

    private sealed class Ticket
    {
        public Ticket(TKey key, int generation)
        {
            Key = key;
            Generation = generation;
        }

        public TKey Key { get; }

        public int Generation { get; }

        public State State { get; set; }
    }

    private sealed class Stock : IBuildAhead
    {
        private readonly NodePool<TKey, TNode> _pool;
        private readonly TKey _key;
        private bool _dropped;

        public Stock(NodePool<TKey, TNode> pool, TKey key)
        {
            _pool = pool;
            _key = key;
            Askers = new NodeClaims<int>(pool._owner);
        }

        public Stack<TNode> Parked { get; } = new();

        public NodeClaims<int> Askers { get; }

        public bool WantsMore => !_dropped && GodotObject.IsInstanceValid(_pool._owner) && _pool._owner.IsInsideTree()
            && Parked.Count < Target;

        // A freed asker's share goes at once, though its claim is only released on the next idle step.
        private int Target
        {
            get
            {
                int sum = 0;
                foreach (var asker in Askers.Owners)
                {
                    if (!asker.IsQueuedForDeletion() && Askers.TryGet(asker, out int count)) { sum += count; }
                }
                return Math.Min(sum, _pool._maxIdle);
            }
        }

        public void Refill()
        {
            if (Parked.Count < Target) { BuildAheadQueue.Instance?.Request(this); }
        }

        public void BuildNext()
        {
            var node = _pool.Build(_key);
            _pool._tickets.AddOrUpdate(node, new Ticket(_key, _pool._generation) { State = State.Parked });
            Parked.Push(node);
        }

        public void Drop()
        {
            _dropped = true;
            foreach (var asker in Askers.Owners.ToList()) { Askers.Release(asker); }
            while (Parked.TryPop(out var node))
            {
                if (GodotObject.IsInstanceValid(node)) { node.QueueFree(); }
            }
        }
    }
}
