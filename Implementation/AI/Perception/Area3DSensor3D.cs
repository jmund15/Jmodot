namespace Jmodot.Implementation.AI.Perception;

using System;
using System.Collections.Generic;
using AI.BB;
using Core.AI.BB;
using Core.AI.Perception;
using Core.Combat.EffectDefinitions;
using Core.Components;
using Core.Identification;
using Core.Stats;
using Jmodot.Core.Math;
using Physics;
using Shared;
using Strategies;

/// <summary>
/// Event-driven radius sensor that detects bodies entering/exiting an Area3D volume
/// and fires percepts into the AI perception pipeline.
///
/// A sensor with no <c>PerceptUpdated</c> subscriber does no tracking work and yields no percepts;
/// a consumer must subscribe before its first physics tick (a manager subscribes in its _Ready).
///
/// Identity resolution uses the dual pattern: body is IIdentifiable → child IIdentifiable fallback.
/// Velocity extracted from CharacterBody3D; zero for static bodies.
///
/// <b>Detection Modes:</b>
/// <list type="bullet">
/// <item><b>Signal-driven (default):</b> Uses Godot's body_entered/body_exited signals.
/// Works for dynamic bodies (CharacterBody3D, RigidBody3D).</item>
/// <item><b>StaticBodyPolling:</b> Uses DirectSpaceState.IntersectShape each physics frame.
/// Required for detecting StaticBody3D because Godot's broadphase does not fire
/// body_entered for static bodies when the Area3D moves as a child of a CharacterBody3D.</item>
/// <item><b>ContinuousTracking:</b> Re-polls tracked bodies each physics frame to update positions.
/// Essential for flee/chase where the target moves within the sensor area.</item>
/// </list>
/// </summary>
[GlobalClass, Tool]
public partial class Area3DSensor3D : Area3D, IAISensor3D, IComponent
{
    /// <summary>
    ///     How a memory of something this sensor saw fades. Empty uses the perception manager's default.
    ///     A decay on the seen thing's own identity wins over both.
    /// </summary>
    [Export] private MemoryDecayStrategy? _defaultDecayStrategy;

    /// <summary>Sense only things of these kinds. Empty senses everything.</summary>
    [ExportGroup("Filtering")]
    [Export] private Godot.Collections.Array<Category> _categoryFilter = new();

    /// <summary>
    /// When enabled, bodies inside the sensor area are re-polled each physics frame
    /// to update their position and velocity. Enable for moving targets (threats, players).
    /// Leave disabled for static targets (obstacles, environment) to avoid per-frame cost.
    /// </summary>
    [ExportGroup("Tracking")]
    [Export] private bool _continuousTracking;

    /// <summary>
    /// When enabled, uses DirectSpaceState.IntersectShape polling instead of body_entered signals.
    /// Required for detecting StaticBody3D nodes, which don't trigger body_entered on a moving Area3D.
    /// </summary>
    [Export] private bool _staticBodyPolling;

    /// <summary>
    /// How often (in seconds) to poll for static bodies. Lower = more responsive, higher = cheaper.
    /// Only used when StaticBodyPolling is enabled.
    /// </summary>
    [Export(PropertyHint.Range, "0.05, 1.0, 0.05")]
    private float _pollInterval = 0.25f;

    /// <summary>
    /// What this sensor reports is felt nearby, not seen: steering can keep clear of it, but it never enters
    /// memory, so nothing picks it as a target. For a sensor that keeps a crowd apart, walls or no walls.
    /// </summary>
    [Export] private bool _proximityOnly;

    public bool ProximityOnly => _proximityOnly;

    /// <summary>
    /// When enabled, overlap alone is not detection: a body only produces percepts while an
    /// occlusion ray from this sensor to it is clear. Blocked bodies stay tracked and re-check
    /// every physics frame, so a target stepping out of cover (or a wall being broken through)
    /// is picked up the moment the sightline opens; losing sight emits one confidence-0 percept,
    /// mirroring body-exit. Applies to the signal/tracking path only, not StaticBodyPolling
    /// (obstacle sensors sense the occluders themselves).
    /// </summary>
    [ExportGroup("Line of Sight")]
    [Export] private bool _requireLineOfSight;

    /// <summary>
    /// Seconds within which every tracked body's sightline is re-checked once. The checks are spread evenly over the
    /// ticks in between, at least one per tick, so a lone target is still checked every tick and only a crowd waits.
    /// 0 checks every body every tick. Seen bodies keep updating their position every tick either way.
    /// </summary>
    [Export(PropertyHint.Range, "0,0.5,0.01,suffix:s")] private float _sightInterval;

    /// <summary>On: this sensor's own <c>Occlusion Mask</c> decides what blocks its sight. Off: the project's
    /// default (<see cref="PerceptionDefaults.SightOcclusionMask3D"/>) decides, so every sensor stays consistent;
    /// the own mask is used only when the project wires no default.</summary>
    [Export] private bool _overrideOcclusionMask;

    /// <summary>Physics layers that BLOCK sight (walls, closed doors) when <c>Override Occlusion Mask</c> is on
    /// or the project wires no default. The ray excludes this sensor's own body and the target, and passes every
    /// creature (<see cref="SceneryRay"/>), so layers shared with creatures are safe to include.</summary>
    [Export(PropertyHint.Layers3DPhysics)] private uint _occlusionMask = 3;

    /// <summary>Vertical offset applied to both ray endpoints — sight runs eye-to-eye, not
    /// feet-to-feet (a ground-level ray would clip floor geometry).</summary>
    [Export] private float _sightHeightOffset = PerceptionDefaults.SightHeight3D;

    /// <summary>Projects a resolved value onto the sensor's SphereShape3D radius, so the physical
    /// detection gate and any stat-reading selection gate are two readings of one authored number.
    /// Leave null to opt out — the authored radius then remains the gate. When an
    /// AttributeFloatDefinition is used, its DefaultValue should equal the authored radius, and the
    /// radius re-projects live whenever the backing stat changes (buffs, run modifiers).</summary>
    [ExportGroup("Range")]
    [Export] private BaseFloatValueDefinition? _rangeDefinition;

    // Key set is the tracked set; value is the identity resolved so far (null until it resolves).
    private readonly Dictionary<Node3D, IIdentifiable?> _trackedBodies = new();
    private readonly HashSet<Node3D> _visibleBodies = new();
    private readonly HashSet<Node3D> _polledBodies = new();
    // Bodies reported as sensed and not yet reported lost, with the identity reported: each is owed one exit report,
    // whatever its identity or the filter says by then.
    private readonly Dictionary<Node3D, Identity> _announced = new();
    private readonly List<Node3D> _trackingPass = new();
    private Category[]? _filterSnapshot;
    private int _sightCursor;
    // One sight query per sensor, re-aimed per check: a query and exclusion array built per check is garbage
    // that grows with the square of the crowd, every tick.
    private PhysicsRayQueryParameters3D? _sightQuery;
    private Godot.Collections.Array<Rid>? _sightExclusions;
    // NOT readonly: IntervalClock is a mutable struct.
    private IntervalClock _pollClock = new();
#if TOOLS
    private int _pollCount;
    private int _sightCheckCount;
#endif
    private CollisionShape3D? _cachedCollisionShape;
    private CollisionObject3D? _agentBody;
    private IStatProvider? _statProvider;
    private bool _resyncPending;
    /// <summary>Every overlapping body, regardless of detection mode. Distinct from _trackedBodies,
    /// which stays empty unless ContinuousTracking or RequireLineOfSight is on — diffing a resize
    /// against that would re-announce every body on a plain sensor.</summary>
    private readonly HashSet<Node3D> _knownOverlaps = new();

    public event Action<IAISensor3D, Percept3D>? PerceptUpdated;

    #region IComponent Implementation

    public bool IsInitialized { get; private set; }

    /// <summary>
    /// Always returns true. A sensor on a stat-less entity (spell body, practice dummy) is valid
    /// configuration, not a failure — returning false would make EntityNodeComponentsInitializer
    /// log an error and skip the component.
    /// </summary>
    public bool Initialize(IBlackboard bb)
    {
        if (bb.TryGet<Node>(BBDataSig.Agent, out var agent)) { _agentBody = agent as CollisionObject3D; }

        if (_rangeDefinition == null)
        {
            IsInitialized = true;
            Initialized();
            return true;
        }

        var shapeNode = ResolveCollisionShape();
        if (shapeNode?.Shape is SphereShape3D sphere)
        {
            // CombatSpawnHelper instantiates N enemies from one cached PackedScene, so Godot
            // hands every instance the SAME inline shape — writing Radius on one would write it
            // for all of them.
            shapeNode.Shape = (Shape3D)sphere.Duplicate(true);
        }

        bb.TryGet(BBDataSig.Stats, out _statProvider);

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        if (_rangeDefinition == null) { return; }

        var shapeNode = ResolveCollisionShape();
        if (shapeNode?.Shape is not SphereShape3D)
        {
            JmoLogger.Warning(this,
                "authored _rangeDefinition will never project — no SphereShape3D on this sensor. The range gate is inert.");
            return;
        }

        SubscribeStatProvider();

        ApplyRange(_rangeDefinition.ResolveFloatValue(_statProvider));
    }

    private void SubscribeStatProvider()
    {
        if (_statProvider == null) { return; }
        this.BindWhileInTree<IStatProvider, Action<Core.Stats.Attribute, Variant>>(_statProvider,
            OnStatProviderStatChanged,
            static (provider, handler) => provider.OnStatChanged += handler,
            static (provider, handler) => provider.OnStatChanged -= handler);
    }

    private void SubscribeBodySignals()
    {
        this.BindWhileInTree<Area3DSensor3D, BodyEnteredEventHandler>(this, OnBodyEntered,
            static (sensor, handler) => sensor.BodyEntered += handler,
            static (sensor, handler) => sensor.BodyEntered -= handler);
        this.BindWhileInTree<Area3DSensor3D, BodyExitedEventHandler>(this, OnBodyExited,
            static (sensor, handler) => sensor.BodyExited += handler,
            static (sensor, handler) => sensor.BodyExited -= handler);
    }

    private void OnStatProviderStatChanged(Core.Stats.Attribute attribute, Variant newValue)
    {
        if (!IsInitialized || _rangeDefinition == null) { return; }
        float range = _rangeDefinition.ResolveFloatValue(_statProvider);
        if (ApplyRange(range))
        {
            JmoLogger.Info(this, $"[Perception] '{GetParent()?.Name}' sensor '{Name}' range changed to {range:0.0}m");
        }
    }

    /// <summary>Projects <paramref name="range"/> onto the sphere radius; true when the radius changed.</summary>
    private bool ApplyRange(float range)
    {
        var shapeNode = ResolveCollisionShape();
        if (shapeNode?.Shape is not SphereShape3D sphere) { return false; }
        if (range <= 0f)
        {
            JmoLogger.Warning(this,
                $"Sensor range resolved to non-positive value ({range}); keeping previous radius {sphere.Radius}. Check the sight_range stat / modifiers.");
            return false;
        }
        // OnStatChanged is coarse — it fires for every attribute, so most calls land here unchanged.
        if (Mathf.IsEqualApprox(sphere.Radius, range)) { return false; }

        sphere.Radius = range;
        // Deferred to a physics frame, not CallDeferred: the physics server only reflects the
        // resized shape after it ticks, so an idle-frame resync reads stale overlaps.
        _resyncPending = true;
        return true;
    }

    /// <summary>
    /// Replays the enter/exit delta after a resize. Whether Godot re-fires body_entered/body_exited
    /// for a resized shape is unverified, and this codebase does not trust engine overlap signals
    /// across state changes — the diff against _knownOverlaps makes this idempotent either way.
    /// </summary>
    private void ResyncOverlaps()
    {
        var current = new HashSet<Node3D>();
        foreach (var body in GetOverlappingBodies())
        {
            current.Add(body);
        }

        foreach (var body in new List<Node3D>(_knownOverlaps))
        {
            if (current.Contains(body)) { continue; }
            if (!body.IsValid())
            {
                _knownOverlaps.Remove(body);
                _trackedBodies.Remove(body);
                _visibleBodies.Remove(body);
                _announced.Remove(body);
                continue;
            }
            OnBodyExited(body);
        }

        foreach (var body in current)
        {
            if (!_knownOverlaps.Contains(body)) { OnBodyEntered(body); }
        }
    }

    /// <summary>
    /// By type, not by name — turret.tscn names this child "ThreatShape" and npc_template.tscn
    /// "AllySensorShape", both of which the old name-based lookup cached null. Absence is a
    /// supported shape (sensors may carry no shape at all), so this must not use the throwing
    /// GetFirstChildOfType variant.
    /// </summary>
    private CollisionShape3D? ResolveCollisionShape()
    {
        if (_cachedCollisionShape != null) { return _cachedCollisionShape; }
        this.TryGetFirstChildOfType(out CollisionShape3D? found);
        _cachedCollisionShape = found;
        return _cachedCollisionShape;
    }

    public event Action Initialized = delegate { };

    #endregion

    // Body signals bind here (not _Ready) so the first physics tick already has them; the helper re-arms
    // them, and the stat subscription OnPostInitialize binds, on every re-entry.
    public override void _EnterTree()
    {
        if (Engine.IsEditorHint()) { return; }
        SubscribeBodySignals();
    }

    public override string[] _GetConfigurationWarnings()
        => [.. base._GetConfigurationWarnings() ?? [], .. ConfigWarnings.SetupFaults(this)];

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
        {
            SetPhysicsProcess(false);
            return;
        }

        // By type, not by name — turret.tscn names this child "ThreatShape" and
        // npc_template.tscn names it "AllySensorShape", both of which cached null.
        ResolveCollisionShape();
    }

    public override void _ExitTree()
    {
        _trackedBodies.Clear();
        _visibleBodies.Clear();
        _polledBodies.Clear();
        _knownOverlaps.Clear();
        _announced.Clear();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_resyncPending)
        {
            _resyncPending = false;
            ResyncOverlaps();
        }

        if (PerceptUpdated == null) { return; }

        // Static body polling via IntersectShape (replaces body_entered for static bodies)
        if (_staticBodyPolling)
        {
            // A non-positive interval polls every tick. One poll covers every fire due this tick:
            // a poll samples current state, so extra fires add nothing.
            if (_pollClock.Advance(delta, _pollInterval) > 0)
            {
                PollStaticBodies();
#if TOOLS
                _pollCount++;
#endif
            }
        }

        if ((!_continuousTracking && !_requireLineOfSight) || _trackedBodies.Count == 0) { return; }

        // Re-poll all tracked bodies to update their positions
        // Use a snapshot to avoid collection modification during iteration
        _trackingPass.Clear();
        _trackingPass.AddRange(_trackedBodies.Keys);
        int count = _trackingPass.Count;
        int checks = _sightInterval > 0f ? Mathf.Clamp(Mathf.CeilToInt(count * delta / _sightInterval), 1, count) : count;
        int firstCheck = _sightCursor % count;
        _sightCursor = (firstCheck + checks) % count;
        for (int i = 0; i < count; i++)
        {
            var body = _trackingPass[i];
            if (!body.IsValid())
            {
                _trackedBodies.Remove(body);
                _visibleBodies.Remove(body);
                _announced.Remove(body);
                continue;
            }
            if (_requireLineOfSight)
            {
                ProcessSighted(body, checkNow: (i - firstCheck + count) % count < checks);
            }
            else if (ResolveTrackedIdentity(body) is { } identifiable)
            {
                EmitPercept(body, identifiable, 1.0f);
            }
            else
            {
                EndReport(body);
            }
        }
    }

    // LOS-gated per-frame detection: emit while visible; on visible→blocked emit one
    // confidence-0 percept (mirrors body-exit); while blocked stay silent.
    private void ProcessSighted(Node3D body, bool checkNow)
    {
        var identifiable = ResolveTrackedIdentity(body);
        if (identifiable == null || !AdmitsIdentity(identifiable.GetIdentity()))
        {
            if (_visibleBodies.Remove(body)) { EndReport(body); }
            return;
        }

        if (checkNow ? HasLineOfSight(body) : _visibleBodies.Contains(body))
        {
            _visibleBodies.Add(body);
            EmitPercept(body, identifiable, 1.0f);
        }
        else if (_visibleBodies.Remove(body))
        {
            EndReport(body);
        }
    }

    private IIdentifiable? ResolveTrackedIdentity(Node3D body)
    {
        if (_trackedBodies.TryGetValue(body, out var cached) && cached != null && IsLive(cached)) { return cached; }
        if (!SensorIdentity.TryResolve(body, out var identifiable)) { return null; }
        _trackedBodies[body] = identifiable;
        return identifiable;
    }

    private static bool IsLive(IIdentifiable identifiable) =>
        identifiable is not GodotObject instance || GodotObject.IsInstanceValid(instance);

    /// <summary>The entity's body: the blackboard's Agent, else the nearest physics-body ancestor; null with neither.</summary>
    private CollisionObject3D? FindOwnEntity()
    {
        if (_agentBody != null) { return _agentBody; }

        for (var node = GetParent(); node != null; node = node.GetParent())
        {
            if (node is PhysicsBody3D body) { return body; }
        }

        return null;
    }

    private bool HasLineOfSight(Node3D body)
    {
#if TOOLS
        _sightCheckCount++;
#endif
        var spaceState = GetWorld3D()?.DirectSpaceState;
        if (spaceState == null) { return true; }

        var offset = Vector3.Up * _sightHeightOffset;
        var query = _sightQuery ??= new PhysicsRayQueryParameters3D();
        query.From = GlobalPosition + offset;
        query.To = body.GlobalPosition + offset;
        query.CollisionMask = ResolvedOcclusionMask;
        var exclude = _sightExclusions ??= new Godot.Collections.Array<Rid>();
        exclude.Clear();
        if (FindOwnEntity() is { } self) { exclude.Add(self.GetRid()); }
        if (body is CollisionObject3D target) { exclude.Add(target.GetRid()); }
        query.Exclude = exclude;
        using var hit = SceneryRay.Cast(spaceState, query, exclude);
        return hit.Count == 0;
    }

    /// <summary>The layers that block this sensor's sight: its own mask when overridden or when no project
    /// default is wired, else the project default.</summary>
    internal uint ResolvedOcclusionMask =>
        _overrideOcclusionMask || PerceptionDefaults.SightOcclusionMask3D is not { } projectMask
            ? _occlusionMask
            : projectMask;

    public Node GetUnderlyingNode() => this;

    #region Static Body Polling

    /// <summary>
    /// Polls for overlapping bodies using DirectSpaceState.IntersectShape.
    /// This bypasses Godot's broken Area3D overlap tracking for StaticBody3D.
    /// Builds the current body set via physics query then delegates to ApplyPollResults.
    /// </summary>
    private void PollStaticBodies()
    {
        if (_cachedCollisionShape?.Shape == null) { return; }

        var spaceState = GetWorld3D()?.DirectSpaceState;
        if (spaceState == null) { return; }

        var query = new PhysicsShapeQueryParameters3D();
        query.Shape = _cachedCollisionShape.Shape;
        query.Transform = GlobalTransform;
        query.CollisionMask = CollisionMask;
        query.CollideWithAreas = false;
        query.CollideWithBodies = true;

        var results = spaceState.IntersectShape(query, 32);

        var currentBodies = new HashSet<Node3D>();
        foreach (var result in results)
        {
            if (result.TryGetValue("collider", out var collider) && collider.Obj is Node3D body)
            {
                if (body == FindOwnEntity()) { continue; }
                currentBodies.Add(body);
            }
        }

        ApplyPollResults(currentBodies);
    }

    /// <summary>
    /// Applies a poll result set: fires percepts for all detected bodies and exits for removed ones.
    /// All currently-detected bodies are refreshed every cycle so static obstacle memories
    /// never expire from ForgetTime-based decay while walls remain within sensor range.
    /// </summary>
    private void ApplyPollResults(HashSet<Node3D> currentBodies)
    {
        // Refresh ALL detected bodies — not just new ones.
        // Static walls are always within range, so "new entries only" means the percept fires
        // once and then the memory decays after ForgetTime with no refresh.
        foreach (var body in currentBodies)
        {
            ProcessDetection(body, 1.0f);
        }

        // Exits: in previous poll but absent from current
        foreach (var body in _polledBodies)
        {
            if (!currentBodies.Contains(body) && body.IsValid())
            {
                ProcessDetection(body, 0.0f);
            }
        }

        _polledBodies.Clear();
        foreach (var body in currentBodies) { _polledBodies.Add(body); }
    }

    #endregion

    #region Test Helpers
#if TOOLS
    internal void SetDefaultDecayStrategy(MemoryDecayStrategy? strategy) => _defaultDecayStrategy = strategy;
    internal void SetCategoryFilter(Godot.Collections.Array<Category> filter)
    {
        _categoryFilter = filter;
        _filterSnapshot = null;
    }
    internal void SetContinuousTracking(bool enabled) => _continuousTracking = enabled;
    internal void SetStaticBodyPolling(bool enabled) => _staticBodyPolling = enabled;
    internal void SetRequireLineOfSight(bool enabled) => _requireLineOfSight = enabled;
    internal void SetProximityOnly(bool enabled) => _proximityOnly = enabled;
    internal void SetSightInterval(float seconds) => _sightInterval = seconds;
    internal void SetOcclusionMask(uint mask)
    {
        _occlusionMask = mask;
        _overrideOcclusionMask = true;
    }
    internal uint AuthoredOcclusionMask => _occlusionMask;
    internal void SetRangeDefinitionForTesting(BaseFloatValueDefinition? definition) => _rangeDefinition = definition;
    internal int VisibleBodyCount => _visibleBodies.Count;
    internal int TrackedBodyCount => _trackedBodies.Count;
    internal int PolledBodyCount => _polledBodies.Count;
    internal int PollCount => _pollCount;
    internal int SightCheckCount => _sightCheckCount;
    internal void SimulateBodyEntered(Node3D body) => OnBodyEntered(body);
    internal void SimulateBodyExited(Node3D body) => OnBodyExited(body);
    internal void SimulatePhysicsTick(double delta) => _PhysicsProcess(delta);
    /// <summary>
    /// Directly exercises ApplyPollResults without a physics query.
    /// Use to test static body polling refresh behavior in unit tests.
    /// </summary>
    internal void SimulatePolledBodies(IEnumerable<Node3D> bodies)
        => ApplyPollResults(new HashSet<Node3D>(bodies));
#endif
    #endregion

    private void OnBodyEntered(Node3D body)
    {
        if (body == FindOwnEntity()) { return; }
        if (!_knownOverlaps.Add(body)) { return; }
        if (_continuousTracking || _requireLineOfSight) { _trackedBodies.TryAdd(body, null); }
        if (_requireLineOfSight)
        {
            // No immediate emit: the space state may be locked during signal flush, and the body
            // may be occluded anyway. The next _PhysicsProcess pass announces it if sighted.
            return;
        }
        ProcessDetection(body, 1.0f);
    }

    private void OnBodyExited(Node3D body)
    {
        _knownOverlaps.Remove(body);
        _trackedBodies.Remove(body);
        if (_requireLineOfSight)
        {
            // Only announce the exit of a body that was ever announced as sighted.
            if (_visibleBodies.Remove(body)) { ProcessDetection(body, 0.0f); }
            return;
        }
        ProcessDetection(body, 0.0f);
    }

    private void ProcessDetection(Node3D body, float confidence)
    {
        // An ending report goes out with the identity it began with, whatever the body says by then.
        if (confidence <= 0f && EndReport(body)) { return; }

        if (!SensorIdentity.TryResolve(body, out var identifiable)) { return; }
        EmitPercept(body, identifiable!, confidence);
    }

    private void EmitPercept(Node3D body, IIdentifiable identifiable, float confidence)
    {
        var identity = identifiable.GetIdentity();
        if (!AdmitsIdentity(identity))
        {
            EndReport(body);
            return;
        }

        if (confidence > 0f) { _announced[body] = identity; }
        else { _announced.Remove(body); }

        Report(body, identity, confidence);
    }

    private bool EndReport(Node3D body)
    {
        if (!_announced.Remove(body, out var identity)) { return false; }
        Report(body, identity, 0.0f);
        return true;
    }

    private void Report(Node3D body, Identity identity, float confidence)
    {
        var strategy = identity.ResolvePerceptionDecay() ?? _defaultDecayStrategy;
        var velocity = ExtractVelocity(body);
        var position = body.GlobalPosition;

        var percept = new Percept3D(
            target: body,
            position: position,
            velocity: velocity,
            identity: identity,
            confidence: confidence,
            decayStrategy: strategy
        );

        PerceptUpdated?.Invoke(this, percept);
    }

    // The filter is authored and never changes at runtime, so it is copied out of the engine array once.
    private bool AdmitsIdentity(Identity identity)
    {
        // An IIdentifiable whose Identity resource is unset has nothing to file a memory under.
        if (identity == null) { return false; }
        var filter = _filterSnapshot ??= System.Linq.Enumerable.ToArray(_categoryFilter);
        if (filter.Length == 0) { return true; }
        foreach (var category in filter)
        {
            if (identity.HasCategory(category)) { return true; }
        }
        return false;
    }

    private static Vector3 ExtractVelocity(Node3D body)
    {
        if (body is CharacterBody3D cb) { return cb.Velocity; }
        if (body is RigidBody3D rb) { return rb.LinearVelocity; }
        return Vector3.Zero;
    }
}
