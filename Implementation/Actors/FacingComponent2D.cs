namespace Jmodot.Implementation.Actors;

using System;
using System.Collections.Generic;
using AI.BB;
using Core.AI.BB;
using Core.Components;
using Core.Shared.Attributes;
using Shared;
using Visual.Animation.Sprite;

/// <summary>
/// Which way a 2D body faces. It turns toward the way the body is steered
/// (<see cref="MovementComponent2D.Pointing"/>), tells the orchestrator, which picks the nearest of its directions for
/// the clip, and turns <see cref="Pivot"/> that same way, so the directions are set in one place.
/// </summary>
[GlobalClass, Tool]
public partial class FacingComponent2D : Node, IComponent, IBlackboardProvider
{
    /// <summary>The animator whose clips show the facing. Its Direction Set is the set of ways the body can face.</summary>
    [Export, RequiredExport] public AnimationOrchestrator Orchestrator { get; private set; } = null!;

    /// <summary>A node turned to the facing, such as the one holding the hitboxes. Its +X is forward. Empty turns nothing.</summary>
    [Export] public Node2D? Pivot { get; private set; }

    /// <summary>The way the body faces when it starts.</summary>
    [Export] public Vector2 Initial { get; private set; } = Vector2.Down;

    private readonly HashSet<StringName> _holders = new();
    private IBlackboard? _bb;
    private MovementComponent2D? _mover;

    /// <summary>The direction faced: one of the orchestrator's directions, as a length-1 vector.</summary>
    public Vector2 Direction { get; private set; }

    /// <summary>Raised with <see cref="Direction"/> each time it changes.</summary>
    public event Action<Vector2> Changed = delegate { };

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    public (StringName Key, object Value)? Provision => (BBDataSig.Facing2D, this);

    public bool Initialize(IBlackboard bb)
    {
        if (Orchestrator == null) { return false; }

        _bb = bb;
        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        _bb!.TryGet(BBDataSig.Movement2D, out _mover);
        Face(Initial);
    }

    public Node GetUnderlyingNode() => this;

    /// <summary>
    /// Turns to <paramref name="direction"/> now, held or not; zero keeps the last facing. While nothing holds the
    /// facing, a steered body turns back on the next physics tick.
    /// </summary>
    public void Face(Vector2 direction)
    {
        if (direction.IsZeroApprox()) { return; }

        Orchestrator.SetDirection(new Vector3(direction.X, 0f, direction.Y));
        var faced = Orchestrator.DirectionSet == null
            ? direction.Normalized()
            : new Vector2(Orchestrator.CurrentAnimationDirection.X, Orchestrator.CurrentAnimationDirection.Z).Normalized();
        if (faced == Direction) { return; }

        Direction = faced;
        if (Pivot != null) { Pivot.Rotation = faced.Angle(); }
        Changed(faced);
    }

    /// <summary>Stops the facing from following the steering until <paramref name="owner"/> and every other holder let go.</summary>
    public void Hold(StringName owner) => _holders.Add(owner);

    /// <summary>Ends <paramref name="owner"/>'s hold. Does nothing when it holds none.</summary>
    public void Release(StringName owner) => _holders.Remove(owner);

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { return; }

        PhysicsOrder.ApplyIfDefault(this, PhysicsOrder.Facing2D);
        this.ValidateRequiredExports();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsInitialized || _mover == null || _holders.Count > 0) { return; }

        Face(_mover.Pointing);
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (Orchestrator != null && Orchestrator.DirectionSet == null)
        {
            warnings.Add("The Orchestrator has no Direction Set, so every clip looks the same whichever way the body faces.");
        }

        warnings.AddRange(ConfigWarnings.SetupFaults(this));
        return warnings.ToArray();
    }
}
