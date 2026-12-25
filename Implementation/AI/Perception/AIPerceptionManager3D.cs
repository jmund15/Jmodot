namespace Jmodot.Implementation.AI.Perception;

using System;
using System.Collections.Generic;
using System.Linq;
using Core.AI;
using Core.AI.BB;
using Core.AI.Perception;
using Core.Identification;
using Core.Shared;
using Godot.Collections;
using Implementation.AI.Perception.Strategies;
using Implementation.Shared;

/// <summary>
///     The central hub of the perception system, acting as the AI's short-term memory. It collects
///     stateless `Percept` events from all registered sensors and manages a stateful collection of
///     `PerceptionInfo` records. It provides the AI Brain with a clean, processed, and efficiently
///     queryable view of the game world.
/// </summary>
[GlobalClass, Tool]
public partial class AIPerceptionManager3D : Node, IGodotNodeInterface, IDebugPanelProvider, IBlackboardProvider
{
    /// <summary>
    /// Published in Phase 0 so perception consumers resolve the manager without the entity root
    /// republishing it by hand.
    /// </summary>
    public (StringName Key, object Value)? Provision => (BB.BBDataSig.PerceptionComp, this);

    private const string CleanupTimerName = "CleanupTimer";
    private const double CleanupIntervalSeconds = 0.25;

    private readonly System.Collections.Generic.Dictionary<Category, HashSet<Perception3DInfo>> _memoryByCategory = new();

    private readonly System.Collections.Generic.Dictionary<Node3D, Perception3DInfo> _memoryByTarget = new();

    private readonly System.Collections.Generic.Dictionary<Node3D, System.Collections.Generic.Dictionary<IAISensor3D, SensorContribution>> _sensorContributions = new();

    /// <summary>A list of all Nodes in the scene that implement the IAISensor interface. Assign in the Godot Editor.</summary>
    [Export] private Array<Node> _sensors = new();

    /// <summary>How multiple sensor contributions are combined into a single fused confidence value.</summary>
    [Export] private FusionMode _fusionMode = FusionMode.Additive;

    /// <summary>
    ///     How a memory fades when neither the seen thing nor the sensor names a decay.
    ///     Leave unset for a default <see cref="LinearMemoryDecay"/>.
    /// </summary>
    [Export] private MemoryDecayStrategy? _defaultDecayStrategy;

    private MemoryDecayStrategy? _builtInDecayStrategy;

    /// <summary>
    ///     Decay applied when neither the target's identity or categories nor the sensor
    ///     resolve one. The built-in default is built once and shared: decay strategies are
    ///     immutable at runtime, and allocating a Resource per target-loss churns the native heap
    ///     for no benefit.
    /// </summary>
    private MemoryDecayStrategy FallbackDecayStrategy
        => this._defaultDecayStrategy ?? (this._builtInDecayStrategy ??= new LinearMemoryDecay());

    public event EventHandler<Perception3DInfo> MemoryAddedEventHandler = delegate { };
    public event EventHandler<Perception3DInfo> MemoryUpdatedEventHandler = delegate { };
    public event EventHandler<Perception3DInfo> MemoryForgottenEventHandler = delegate { };

    public override string[] _GetConfigurationWarnings() => ConfigWarnings.SetupFaults(this);

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { return; }

        foreach (var node in this._sensors)
        {
            if (node is IAISensor3D sensor)
            {
                this.BindWhileInTree<IAISensor3D, Action<IAISensor3D, Percept3D>>(sensor, OnPerceptUpdated,
                    static (s, h) => s.PerceptUpdated += h, static (s, h) => s.PerceptUpdated -= h);

                if (node is Node sensorNode)
                {
                    this.WatchForRemoval(sensor, sensorNode);
                }
            }
        }

        this.StartCleanupTimer();
    }

    /// <summary>The timer that re-fuses fading memories and forgets the dead ones.</summary>
    private void StartCleanupTimer()
    {
        var timer = new Timer { Name = CleanupTimerName, WaitTime = CleanupIntervalSeconds, Autostart = true };
        this.AddChild(timer);
        GameClock.AddPhysicsTimer(this, CleanupTimerName, false);
        timer.Timeout += this.OnCleanupTimerTimeout;
    }

    private void WatchForRemoval(IAISensor3D sensor, Node sensorNode)
        => sensorNode.OnRemovedFromTree(() =>
        {
            if (!IsInstanceValid(this)) { return; }

            this.HandleSensorRemoved(sensor);
            if (!IsInstanceValid(sensorNode)) { return; }

            // The watch is spent, and a sensor kept alive outside the tree can come back.
            sensorNode.Connect(Node.SignalName.TreeEntered, Callable.From(() =>
            {
                if (IsInstanceValid(this)) { this.WatchForRemoval(sensor, sensorNode); }
            }), (uint)ConnectFlags.OneShot);
        });

    internal void HandleSensorRemoved(IAISensor3D sensor)
    {
        var targetsToRefuse = new List<(Node3D target, Identity identity)>();

        foreach (var kvp in this._sensorContributions)
        {
            if (!kvp.Value.TryGetValue(sensor, out var contrib))
            {
                continue;
            }

            contrib.SensingActive = false;
            contrib.ExitTime = GameClock.NowSeconds;

            if (this._memoryByTarget.TryGetValue(kvp.Key, out var info))
            {
                targetsToRefuse.Add((kvp.Key, info.Identity));
            }
        }

        foreach (var (target, identity) in targetsToRefuse)
        {
            this.RefuseAndPush(target, identity);
        }
    }

    // A target that is freed or queued for deletion may never get an exit report from the sensors holding it.
    private void LoseEverySense(Node3D target)
    {
        foreach (var contribution in this._sensorContributions[target].Values)
        {
            if (!contribution.SensingActive) { continue; }
            contribution.SensingActive = false;
            contribution.ExitTime = GameClock.NowSeconds;
        }
    }

    private const float ConfidenceEpsilon = 0.001f;

    private void OnPerceptUpdated(IAISensor3D sensor, Percept3D percept)
    {
        if (percept.Target == null || percept.Identity == null)
        {
            return;
        }

        if (!this._sensorContributions.TryGetValue(percept.Target, out var contributions))
        {
            contributions = new System.Collections.Generic.Dictionary<IAISensor3D, SensorContribution>();
            this._sensorContributions.Add(percept.Target, contributions);
        }

        if (percept.Confidence > ConfidenceEpsilon)
        {
            if (!contributions.TryGetValue(sensor, out var contrib))
            {
                contrib = new SensorContribution();
                contributions.Add(sensor, contrib);
            }

            contrib.BaseConfidence = percept.Confidence;
            contrib.Position = percept.LastKnownPosition;
            contrib.Velocity = percept.LastKnownVelocity;
            contrib.DecayStrategy = percept.DecayStrategy ?? this.FallbackDecayStrategy;
            contrib.SensingActive = true;
            contrib.LastUpdateTime = percept.Timestamp;
        }
        else if (contributions.TryGetValue(sensor, out var contrib))
        {
            contrib.SensingActive = false;
            contrib.ExitTime = percept.Timestamp;
        }

        this.RefuseAndPush(percept.Target, percept.Identity);
    }

    private void RefuseAndPush(Node3D target, Identity identity)
    {
        if (identity == null)
        {
            JmoLogger.Warning(this, $"RefuseAndPush: null identity for target '{target?.Name}' — skipping");
            return;
        }

        if (!this._sensorContributions.TryGetValue(target, out var contributions))
        {
            return;
        }

        List<IAISensor3D>? deadKeys = null;
        bool sensing = false;
        foreach (var kvp in contributions)
        {
            if (!kvp.Value.IsAlive)
            {
                (deadKeys ??= new List<IAISensor3D>()).Add(kvp.Key);
                continue;
            }
            if (kvp.Value.SensingActive) { sensing = true; }
        }

        if (deadKeys != null)
        {
            foreach (var key in deadKeys) { contributions.Remove(key); }
        }

        if (contributions.Count == 0)
        {
            this._sensorContributions.Remove(target);
            this.LetMemoryDecay(target);
            return;
        }

        if (!sensing)
        {
            this.LetMemoryDecay(target);
            return;
        }

        var fusedConfidence = PerceptionFusion.FuseConfidence(contributions.Values, this._fusionMode);
        var best = PerceptionFusion.SelectBestContribution(contributions.Values);
        var newest = PerceptionFusion.SelectNewestContribution(contributions.Values);
        if (best == null || newest == null) { return; }

        var fusedPercept = new Percept3D(
            target: target,
            position: newest.Position,
            velocity: newest.Velocity,
            identity: identity,
            confidence: fusedConfidence,
            decayStrategy: best.DecayStrategy,
            // Fusing again is not a new sighting: a reader that asks how old the memory is means the last sensor report.
            timestamp: newest.LastUpdateTime
        );

        if (this._memoryByTarget.TryGetValue(target, out var existingInfo))
        {
            // The cache is keyed by the identity's categories, so a refresh under the same identity leaves it right.
            bool sameIdentity = ReferenceEquals(existingInfo.Identity, identity);
            if (!sameIdentity) { this.RemoveFromCategoryCache(existingInfo); }
            existingInfo.Update(fusedPercept);
            if (!sameIdentity) { this.AddToCategoryCache(existingInfo); }
            this.MemoryUpdatedEventHandler.Invoke(this, existingInfo);
        }
        else
        {
            var newInfo = new Perception3DInfo(fusedPercept);
            this._memoryByTarget.Add(target, newInfo);
            this.AddToCategoryCache(newInfo);
            JmoLogger.Debug(this, $"[Perception] '{identity.IdentityName}' detected (confidence={fusedConfidence:F2})");
            this.MemoryAddedEventHandler.Invoke(this, newInfo);
        }
    }

    /// <summary>
    ///     Every sensor lost the target: the memory goes to its remembered state once and decays on its own clock.
    ///     Re-fusing the still-decaying contributions here would republish them as a fresh sighting, and with no
    ///     later sensor event to re-fuse again, the memory would stay at that confidence for good.
    /// </summary>
    private void LetMemoryDecay(Node3D target)
    {
        if (!this._memoryByTarget.TryGetValue(target, out var info) || !info.IsSensing)
        {
            return;
        }

        this.RemoveFromCategoryCache(info);
        info.Update(new Percept3D(
            target: target,
            position: info.LastKnownPosition,
            velocity: Vector3.Zero,
            identity: info.Identity!,
            confidence: 0f,
            decayStrategy: info.Identity?.ResolvePerceptionDecay() ?? this.FallbackDecayStrategy));
        this.AddToCategoryCache(info);
        this.MemoryUpdatedEventHandler.Invoke(this, info);
    }

    private void AddToCategoryCache(Perception3DInfo info)
    {
        if (info.Identity?.Categories == null)
        {
            return;
        }

        foreach (var category in info.Identity.Categories)
        {
            if (category == null)
            {
                continue;
            }

            if (!this._memoryByCategory.TryGetValue(category, out var set))
            {
                set = new HashSet<Perception3DInfo>();
                this._memoryByCategory.Add(category, set);
            }

            set.Add(info);
        }
    }

    private void RemoveFromCategoryCache(Perception3DInfo info)
    {
        if (info.Identity?.Categories == null)
        {
            return;
        }

        foreach (var category in info.Identity.Categories)
        {
            if (category == null)
            {
                continue;
            }

            if (this._memoryByCategory.TryGetValue(category, out var set))
            {
                set.Remove(info);
            }
        }
    }

    /// <summary>
    ///     Runs on each tick of the cleanup timer: periodic cleanup and re-fusion of decaying contributions.
    ///     Re-fuses all targets with active sensor contributions to provide smooth confidence updates.
    ///     Prunes fully dead targets from memory.
    /// </summary>
    private void OnCleanupTimerTimeout()
    {
        var targetsToRefuse = this._sensorContributions.Keys.ToList();
        foreach (var target in targetsToRefuse)
        {
            if (!this._memoryByTarget.TryGetValue(target, out var info))
            {
                continue;
            }

            if (!target.IsValid()) { this.LoseEverySense(target); }

            this.RefuseAndPush(target, info.Identity);
        }

        var forgottenKeys = this._memoryByTarget
            .Where(kvp => !kvp.Value.IsActive && !this._sensorContributions.ContainsKey(kvp.Key))
            .Select(kvp => kvp.Key).ToList();

        foreach (var key in forgottenKeys)
        {
            if (!this._memoryByTarget.TryGetValue(key, out var info))
            {
                continue;
            }

            JmoLogger.Debug(this, $"[Perception] '{info.Identity?.IdentityName}' forgotten");
            this.MemoryForgottenEventHandler.Invoke(this, info);
            this.RemoveFromCategoryCache(info);
            this._memoryByTarget.Remove(key);
        }
    }

    #region IDebugPanelProvider

    private DebugPerceptionPanel? _debugPanel;

    public string DebugTabName => "Perception";
    public int DebugTabOrder => 5;
    public bool HasDebugData => _sensors.Count > 0;

    /// <summary>The registered sensors exposed for debug visualization.</summary>
    public IReadOnlyList<IAISensor3D> RegisteredSensors =>
        _sensors.OfType<IAISensor3D>().ToList();

    /// <summary>The fusion mode currently in use.</summary>
    public FusionMode CurrentFusionMode => _fusionMode;

    public Control CreateDebugContent()
    {
        _debugPanel = new DebugPerceptionPanel();
        _debugPanel.Init(this);
        return _debugPanel;
    }

    public void UpdateDebugContent(double delta)
    {
        _debugPanel?.Refresh();
    }

    public void OnDebugContentHidden() { }

    #endregion

    #region Test Helpers
#if TOOLS
    internal void SetSensors(Array<Node> sensors) => _sensors = sensors;
    internal void SetFusionMode(FusionMode mode) => _fusionMode = mode;
    internal void SetDefaultDecayStrategy(MemoryDecayStrategy? strategy) => _defaultDecayStrategy = strategy;
    internal MemoryDecayStrategy _TestResolveFallbackDecay() => FallbackDecayStrategy;

    /// <summary>
    /// Injects a percept directly into the perception pipeline, bypassing sensor physics.
    /// Use when test nodes can't provide accurate GlobalPosition (orphan nodes).
    /// </summary>
    internal void InjectPercept(IAISensor3D sensor, Percept3D percept) =>
        OnPerceptUpdated(sensor, percept);

    /// <summary>Triggers the cleanup timer manually for testing memory pruning.</summary>
    internal void SimulateCleanupTimer() => OnCleanupTimerTimeout();
#endif
    #endregion

    #region Public API for AI Brain & Other Systems

    /// <summary>Tries to retrieve the memory record for a specific target.</summary>
    public bool TryGetMemoryOf(Node3D target, out Perception3DInfo info)
    {
        return this._memoryByTarget.TryGetValue(target, out info) && info.IsActive;
    }

    /// <summary>Returns an enumerable collection of all currently active memory records.</summary>
    public IEnumerable<Perception3DInfo> GetAllActiveMemories()
    {
        return this._memoryByTarget.Values.Where(info => info.IsActive);
    }

    /// <summary>The active memories in <paramref name="category"/>; a foreach over it allocates nothing.</summary>
    public CategoryMemories GetSensedByCategory(Category category)
        => new(this._memoryByCategory.TryGetValue(category, out var memorySet) ? memorySet : null);

    /// <summary>
    ///     Finds the most prominent (highest confidence) active memory belonging to a specific category. This is a highly
    ///     performant query. Among equally confident memories, the one nearest <paramref name="nearestTo"/> wins;
    ///     without it, which of them is returned is unspecified.
    /// </summary>
    public Perception3DInfo? GetBestMemoryForCategory(Category category, Vector3? nearestTo = null)
    {
        var memorySet = GetSensedByCategory(category);

        Perception3DInfo bestMatch = null;
        var maxConfidence = -1.0f;
        var bestDistance = float.PositiveInfinity;

        foreach (var info in memorySet)
        {
            if (!info.IsActive) { continue; }

            var confidence = info.CurrentConfidence;
            var distance = nearestTo?.DistanceSquaredTo(info.LastKnownPosition) ?? 0f;
            if (confidence > maxConfidence || (confidence == maxConfidence && distance < bestDistance))
            {
                maxConfidence = confidence;
                bestDistance = distance;
                bestMatch = info;
            }
        }

        return bestMatch;
    }

    public IEnumerable<Perception3DInfo> GetSensedByCollLayer(int collLayer)
    {
        return this._memoryByTarget.Keys.OfType<CollisionObject3D>()
            .Where(obj => IsInstanceValid(obj) && obj.GetCollisionLayerValue(collLayer))
            .Select(obj => this._memoryByTarget[obj]);
    }

    public Node GetUnderlyingNode()
    {
        return this;
    }

    #endregion
}
