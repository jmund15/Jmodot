namespace Jmodot.Implementation.AI.BehaviorTree;

using System.Collections.Generic;
using System.Linq;
using Composites;
using Core.AI;
using Core.AI.BB;
using Core.Combat;
using Debug;
using HSM;
using Shared;
using Shared.GodotExceptions;
using Tasks;

/// <summary>
/// A tree of steps, run by the state above it. The state enters and exits the tree; the tree ticks its root step and
/// reports each end through <see cref="TreeFinishedLoop"/>. An ended tree stays stopped until its state calls
/// <see cref="StartOver"/> or leaves.
/// </summary>
[GlobalClass, Tool]
public partial class BehaviorTree : Node, IDebugPanelProvider
{
    #region EXPORTS & PROPERTIES

    /// <summary>The creature the steps act on. Set by <see cref="Init"/>.</summary>
    public Node AgentNode { get; private set; } = null!;

    /// <summary>The creature's blackboard. Set by <see cref="Init"/>.</summary>
    public IBlackboard Blackboard { get; private set; } = null!;

    /// <summary>
    /// If true, a debug overlay will be instantiated to visualize the tree's activity at runtime.
    /// </summary>
    [ExportGroup("Debugging")]
    [Export] private bool _enableDebugView = false;

    /// <summary>The screen corner the debug panel opens in.</summary>
    [Export] private DebugAIPanel.DebugViewPosition _debugViewPosition = DebugAIPanel.DebugViewPosition.TopLeft;

    private const int MaxDeliveriesPerFrame = 8;

    private readonly Queue<TaskStatus> _pendingTerminals = new();
    private bool _delivering;
    private bool _backoff;
    private int _deliveriesThisFrame;
    private int _deferredInEpisode;
    private int _deferredQueued;
    private double _simSeconds;
    private double _nextFinishedLogAt;
    private double _nextRestartLogAt;

    public bool IsInitialized { get; private set; }
    public BehaviorTask RootTask { get; private set; } = null!; // Set in Init(), exception if missing

    /// <summary>The moment this tree's state was entered, which its steps' Start When checks count from.</summary>
    internal CombatLogMark StartedAt { get; private set; }

    private bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        private set
        {
            if (_enabled == value) { return; }
            _enabled = value;
            EmitSignal(_enabled ? SignalName.TreeEnabled : SignalName.TreeDisabled);
        }
    }

    #endregion

    #region SIGNALS

    [Signal] public delegate void TreeInitializedEventHandler();
    [Signal] public delegate void TreeEnabledEventHandler();
    [Signal] public delegate void TreeDisabledEventHandler();
    [Signal] public delegate void TreeFinishedLoopEventHandler(TaskStatus treeStatus);
    [Signal] public delegate void TreeResetEventHandler();

    #endregion

    #region IDebugPanelProvider

    public string DebugTabName => GetParent() is BTState btState
        ? $"{btState.Name.ToString().Replace("State", "")} BT"
        : Name;

    public int DebugTabOrder => 10 + GetIndex();

    public bool HasDebugData => RootTask != null;

    public Control CreateDebugContent()
    {
        if (RootTask == null) { return new Label { Text = $"{Name}: Not initialized" }; }

        var debugBT = new DebugBTComponent { EmbeddedMode = true };
        debugBT.Init(RootTask, Name, AgentNode as Node3D);
        debugBT.BuildTreeView();

        TreeEnabled += debugBT.OnTreeEnabled;
        TreeDisabled += debugBT.OnTreeDisabled;
        TreeReset += debugBT.OnTreeReset;

        debugBT.TreeExiting += () =>
        {
            TreeEnabled -= debugBT.OnTreeEnabled;
            TreeDisabled -= debugBT.OnTreeDisabled;
            TreeReset -= debugBT.OnTreeReset;
        };

        // If BT is already enabled, show immediately (signal was emitted before subscription)
        if (Enabled)
        {
            debugBT.OnTreeEnabled();
        }

        return debugBT;
    }

    public void UpdateDebugContent(double delta)
    {
        // Timer updates handled by DebugBTComponent's own _Process
    }

    public void OnDebugContentHidden()
    {
        // No expensive work to pause
    }

    #endregion

    #region LIFECYCLE & PROCESSING

    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint() || !Enabled || !IsInitialized) { return; }
        RootTask?.ProcessFrame((float)delta);
    }

    public override void _PhysicsProcess(double delta)
    {
        _deliveriesThisFrame = 0;
        _simSeconds += delta;
        if (Engine.IsEditorHint() || !Enabled || !IsInitialized) { return; }

        DrainPendingAtFrameHead();
        RootTask?.ProcessPhysics((float)delta);
    }

    /// <summary>
    /// Initializes the Behavior Tree and all its child tasks.
    /// This must be called before Enter().
    /// </summary>
    /// <param name="agent">The Node that the tree will be controlling.</param>
    /// <param name="bb">The IBlackboard instance for data communication.</param>
    public virtual void Init(Node agent, IBlackboard bb)
    {
        if (IsInitialized) { return; }

        AgentNode = agent;
        Blackboard = bb;

        if (!this.TryGetFirstChildOfType<BehaviorTask>(out var rootTask, false) || rootTask == null)
        {
            throw new NodeConfigurationException($"BehaviorTree '{Name}' requires a child node that inherits from BehaviorTask to serve as its root.", this);
        }

        RootTask = rootTask;
        RootTask.Init(AgentNode, Blackboard);

        // Walk up to find the entity root and check for dashboard presence
        bool dashboardPresent = false;
        var entityRoot = GetParent()?.GetParent(); // BT → BTState → CompoundState → Entity (or BT → Entity)
        if (GetParent() is BTState)
        {
            entityRoot = GetParent()?.GetParent()?.GetParent(); // BT → BTState → CompoundState → Entity
        }
        if (entityRoot != null)
        {
            dashboardPresent = entityRoot.TryGetFirstChildOfType<AIDebugDashboard>(out _, true);
        }
        if (_enableDebugView && !Engine.IsEditorHint() && !dashboardPresent)
        {
            var debugComponent = new DebugBTComponent();
            AddChild(debugComponent);
            debugComponent.Init(RootTask, Name, AgentNode as Node3D);
            debugComponent.SetDisplayPosition(_debugViewPosition);
            debugComponent.BuildTreeView();

            TreeEnabled += debugComponent.OnTreeEnabled;
            TreeDisabled += debugComponent.OnTreeDisabled;
            TreeReset += debugComponent.OnTreeReset;
        }

        IsInitialized = true;
        EmitSignal(SignalName.TreeInitialized);
    }

    /// <summary>
    /// Activates the Behavior Tree, causing it to start processing.
    /// </summary>
    public virtual void Enter()
    {
        if (!IsInitialized)
        {
            JmoLogger.Error(this, "Attempted to Enter() BehaviorTree before it was initialized. Call Init() first.");
            return;
        }

        ResetDelivery();
        StartedAt = CombatLog.MarkNow(Blackboard);
        Enabled = true;
        RootTask.TaskStatusChanged += OnRootTaskStatusChanged;
        RootTask.Enter();
    }

    /// <summary>
    /// Deactivates the Behavior Tree, stopping all processing.
    /// </summary>
    public virtual void Exit()
    {
        if (!IsInitialized) { return; }

        ResetDelivery();
        Enabled = false;
        RootTask.TaskStatusChanged -= OnRootTaskStatusChanged;
        RootTask.Exit();
    }

    #endregion

    #region EVENT_HANDLERS & HELPERS

    private void OnRootTaskStatusChanged(TaskStatus newStatus)
    {
        // We only care about terminal states (SUCCESS or FAILURE) at the root level.
        if (newStatus is TaskStatus.Running or TaskStatus.Fresh)
        {
            return;
        }

        if (_delivering || _deliveriesThisFrame >= DeliveryLimit)
        {
            _pendingTerminals.Enqueue(newStatus);
            return;
        }

        DeliverAndDrain(newStatus);
    }

    /// <summary>
    /// A terminal that arrives while another is being delivered (a root that fails inside its own
    /// <c>Enter</c>, or a hosting state that answers <see cref="TreeFinishedLoop"/> with Exit + Enter) is queued
    /// and delivered after the outer call returns, so same-frame stack depth stays flat.
    /// </summary>
    private void DeliverAndDrain(TaskStatus first)
    {
        _delivering = true;
        try
        {
            var status = first;
            while (true)
            {
                DeliverTerminal(status);
                if (!TryDequeueDeliverable(out status)) { break; }
            }
        }
        finally
        {
            _delivering = false;
        }

        NoteDeferred();
    }

    private int DeliveryLimit => _backoff ? 1 : MaxDeliveriesPerFrame;

    private bool TryDequeueDeliverable(out TaskStatus status)
    {
        status = default;
        while (_pendingTerminals.Count > 0)
        {
            if (_deliveriesThisFrame >= DeliveryLimit) { return false; }

            var queued = _pendingTerminals.Dequeue();
            if (_deferredQueued > 0) { _deferredQueued--; }
            if (Enabled && RootTask.Status == queued)
            {
                status = queued;
                return true;
            }
        }

        return false;
    }

    private void NoteDeferred()
    {
        if (_pendingTerminals.Count == 0) { return; }

        if (!_backoff)
        {
            _backoff = true;
            JmoLogger.Warning(this, $"[BT] terminal delivery capped at {MaxDeliveriesPerFrame} per frame for '{Name}'; deferring the rest, one per frame.");
        }

        _deferredInEpisode += _pendingTerminals.Count - _deferredQueued;
        _deferredQueued = _pendingTerminals.Count;
    }

    private void DrainPendingAtFrameHead()
    {
        if (_pendingTerminals.Count > 0 && !_delivering)
        {
            if (TryDequeueDeliverable(out var status)) { DeliverAndDrain(status); }
            else { NoteDeferred(); }
        }

        if (_backoff && _pendingTerminals.Count == 0 && RootTask.Status == TaskStatus.Running) { EndBackoff(); }
    }

    private void EndBackoff()
    {
        if (!_backoff) { return; }

        _backoff = false;
        JmoLogger.Warning(this, $"[BT] terminal delivery resumed, {_deferredInEpisode} deferred for '{Name}'.");
        _deferredInEpisode = 0;
    }

    /// <summary>
    /// A restart that begins outside any delivery starts a new cascade: the queue is dropped (its entries
    /// belong to the previous root run), and unless a delivery is on the stack the frame count and any backoff
    /// episode end with it. A reentrant Exit + Enter keeps both, so a hosting state's self-transition stays capped.
    /// </summary>
    private void ResetDelivery()
    {
        _pendingTerminals.Clear();
        _deferredQueued = 0;
        if (_delivering) { return; }

        _deliveriesThisFrame = 0;
        EndBackoff();
    }

    private bool TryClaimLogSlot(ref double nextAllowedAt)
    {
        var throttled = _backoff || _deliveriesThisFrame > 1;
        if (throttled && _simSeconds < nextAllowedAt) { return false; }

        nextAllowedAt = _simSeconds + 1.0;
        return true;
    }

    private void DeliverTerminal(TaskStatus newStatus)
    {
        _deliveriesThisFrame++;
        if (TryClaimLogSlot(ref _nextFinishedLogAt))
        {
            JmoLogger.Debug(this, $"[BT] Tree root task '{RootTask.Name}' finished with status {newStatus}.");
        }

        EmitSignal(SignalName.TreeFinishedLoop, (long)newStatus);
    }

    /// <summary>
    /// Runs an ended tree again from its root while its state stays. A root that ends at once each time is paced:
    /// a few ends per frame, then one, so it cannot hold the frame.
    /// </summary>
    public void StartOver()
    {
        if (!Enabled) { return; }
        if (TryClaimLogSlot(ref _nextRestartLogAt)) { JmoLogger.Debug(this, "[BT] The tree starts over."); }

        EmitSignal(SignalName.TreeReset);
        RootTask.Exit();
        RootTask.Enter();
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();

        var children = GetChildren();
        if (children.Count(c => c is BehaviorTask) == 0)
        {
            warnings.Add("BehaviorTree must have one child that inherits from BehaviorTask to act as the root.");
        }
        if (children.Count(c => c is BehaviorTask) > 1)
        {
            warnings.Add("BehaviorTree should only have one BehaviorTask child (the root task).");
        }

        return warnings.ToArray();
    }

    #endregion
}
