namespace Jmodot.Implementation.Shared;

using System;
using System.Runtime.CompilerServices;
using Godot;

/// <summary>
/// The parked state of a pooled node: disabled and hidden until whoever holds it wakes it, whatever type it knows the
/// node by.
/// </summary>
public static class PooledNode
{
    // What a node was authored with, so that waking gives back exactly that.
    private static readonly ConditionalWeakTable<Node, Authored> AuthoredState = new();

    /// <summary>
    /// Puts a node taken from a pool into play. Place it first: it enters the physics world where it stands. A node
    /// that no pool parked logs an Error and is left as it is.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is null.</exception>
    public static void Wake(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!AuthoredState.TryGetValue(node, out var authored))
        {
            JmoLogger.Error(node, $"'{node.Name}' cannot be woken: no pool parked it.");
            return;
        }

        // The node was moved a moment ago, and the physics server hears of that only at the next flush.
        if (node is Node3D spatial) { spatial.ForceUpdateTransform(); }
        if (node is Node2D flat) { flat.ForceUpdateTransform(); }
        SetVisible(node, authored.Visible);
        node.ProcessMode = authored.ProcessMode;
        node.ResetPhysicsInterpolation();
    }

    // Parking a node that is already parked keeps what was recorded the first time.
    internal static void Park(Node node)
    {
        AuthoredState.GetValue(node, n => new Authored(n.ProcessMode, IsVisible(n)));
        node.ProcessMode = Node.ProcessModeEnum.Disabled;
        SetVisible(node, false);
    }

    private static bool IsVisible(Node node) => node switch
    {
        Node3D spatial => spatial.Visible,
        CanvasItem item => item.Visible,
        CanvasLayer layer => layer.Visible,
        _ => true,
    };

    private static void SetVisible(Node node, bool visible)
    {
        if (node is Node3D spatial) { spatial.Visible = visible; }
        else if (node is CanvasItem item) { item.Visible = visible; }
        else if (node is CanvasLayer layer) { layer.Visible = visible; }
    }

    private sealed record Authored(Node.ProcessModeEnum ProcessMode, bool Visible);
}
