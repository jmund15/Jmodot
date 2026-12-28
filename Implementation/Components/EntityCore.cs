namespace Jmodot.Implementation.Components;

using System;
using System.Collections.Generic;
using System.Linq;
using AI.BB;
using AI.HSM;
using Core.AI.BB;
using Core.Input;
using Core.Stats;
using Shared;
using Stats;

/// <summary>
/// Starts and runs the entity it is a child of, so its body needs no script. Once the body is ready it fills the
/// blackboard, loads <see cref="StatSheet"/>, starts every component and then the state machine, and ticks the machine.
/// </summary>
/// <remarks>
/// It keeps the blackboard the body already has, else makes one, and sets <see cref="BBDataSig.Agent"/> (the body),
/// <see cref="BBDataSig.Stats"/> and <see cref="BBDataSig.IntentSource"/> (from the body's children) and
/// <see cref="BBDataSig.EntitySeed"/> when none is set. A root that hands settings to its children does so in
/// <c>_Ready</c>, which runs before the core starts. The machine ticks at <see cref="PhysicsOrder.States"/>.
/// </remarks>
[GlobalClass, Tool]
public partial class EntityCore : Node
{
    /// <summary>The stats the entity starts with, loaded into the body's StatController. Empty loads none.</summary>
    [Export] public EntityStatSheet? StatSheet { get; private set; }

    /// <summary>The state machine that runs the entity. Empty takes the body's first CompoundState child.</summary>
    [Export] public CompoundState? StateMachine { get; private set; }

    /// <summary>The entity's blackboard. Null until the core starts.</summary>
    public IBlackboard Blackboard { get; private set; } = null!;

    /// <summary>Raised once, after the components started and the machine entered its first state.</summary>
    public event Action Started = delegate { };

    private CompoundState? _machine;

    /// <summary>The core of <paramref name="entity"/>, the one its direct child, else null.</summary>
    public static EntityCore? Of(Node entity)
        => entity.TryGetFirstChildOfType<EntityCore>(out var core, includeSubChildren: false) ? core : null;

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { return; }

        PhysicsOrder.ApplyIfDefault(this, PhysicsOrder.States);
        var body = GetParent();
        // A parent is ready after all its children are, so every component exists and has had its own _Ready.
        if (body.IsNodeReady()) { Start(); }
        else { body.Connect(Node.SignalName.Ready, Callable.From(Start), (uint)ConnectFlags.OneShot); }
    }

    public override void _Process(double delta)
    {
        if (_machine is { IsActive: true }) { _machine.ProcessFrame((float)delta); }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_machine is { IsActive: true }) { _machine.ProcessPhysics((float)delta); }
    }

    public override void _ExitTree()
    {
        // A body that is only moved to another parent keeps its state.
        if (_machine is { IsActive: true } && GetParent().IsQueuedWithAncestors()) { _machine.Exit(); }
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        var body = GetParent();
        if (body != null && Of(body) != this)
        {
            warnings.Add("This body already has an EntityCore, so this one does nothing.");
        }

        if (StatSheet != null && body != null && !body.GetChildren().Any(ConfigWarnings.RunsScript<StatController>))
        {
            warnings.Add("Stat Sheet has nowhere to go: give the body a StatController child.");
        }

        warnings.AddRange(ConfigWarnings.SetupFaults(this));
        return warnings.ToArray();
    }

    private void Start()
    {
        var body = GetParent();
        if (Of(body) != this)
        {
            JmoLogger.Error(this, "This body already has an EntityCore, so this one does nothing.");
            return;
        }

        if (!body.TryGetFirstChildOfInterface<IBlackboard>(out var blackboard, includeSubChildren: false))
        {
            var made = new AI.BB.Blackboard { Name = "Blackboard" };
            body.AddChild(made);
            blackboard = made;
        }

        Blackboard = blackboard!;
        Blackboard.Set(BBDataSig.Agent, body);
        if (body.TryGetFirstChildOfType<StatController>(out var stats, includeSubChildren: false))
        {
            if (StatSheet != null) { stats!.InitializeFromStatSheet(StatSheet); }
            Blackboard.Set(BBDataSig.Stats, (IStatProvider)stats!);
        }
        else if (StatSheet != null)
        {
            JmoLogger.Error(this, "Stat Sheet is set and the body has no StatController child, so no stat is loaded.");
        }

        if (body.TryGetFirstChildOfInterface<IIntentSource>(out var intent, includeSubChildren: false))
        {
            Blackboard.Set(BBDataSig.IntentSource, intent!);
        }

        if (!Blackboard.TryGet<int>(BBDataSig.EntitySeed, out _))
        {
            Blackboard.Set(BBDataSig.EntitySeed, (int)body.GetInstanceId());
        }

        EntityNodeComponentsInitializer.InitializeComponents(body, Blackboard);

        _machine = StateMachine
            ?? (body.TryGetFirstChildOfType<CompoundState>(out var first, includeSubChildren: false) ? first : null);
        _machine?.Init(body, Blackboard);
        _machine?.Enter();
        Started();
    }
}
