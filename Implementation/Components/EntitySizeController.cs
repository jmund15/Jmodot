namespace Jmodot.Implementation.Components;

using System;
using System.Collections.Generic;
using Godot;
using AI.BB;
using Core.AI.BB;
using Core.AI.Perception;
using Core.Components;
using Core.Pooling;
using Core.Shared.Attributes;
using Core.Stats;
using Shared;
using GCol = Godot.Collections;
using StatAttribute = Core.Stats.Attribute;

/// <summary>
/// Generic size controller for any entity (spells, wizards, etc.).
/// Automatically discovers collision shapes, subscribes to size stat changes,
/// and scales all shapes + optional visual root. A shape below an <see cref="IAISensor3D"/> is what the entity
/// perceives, not its body, and keeps its own range.
///
/// CONFIGURATION:
/// - SizeAttribute: REQUIRED - must be set in editor (no default fallback)
/// - MinSize/MaxSize: Configurable bounds (defaults allow shrinking like spells)
///
/// BLACKBOARD REQUIREMENTS:
/// - BBDataSig.Stats (required): StatController containing the size attribute
/// - BBDataSig.Agent (optional): Node root for collision shape discovery
/// </summary>
[GlobalClass]
public partial class EntitySizeController : Node, IComponent, IPoolResetable
{
    /// <summary>
    /// Default minimum size - entities can shrink but shouldn't completely disappear.
    /// Set MinSize=1.0 to prevent shrinking (wizard behavior).
    /// </summary>
    public const float DEFAULT_MIN_SIZE = 0.25f;

    /// <summary>
    /// Default maximum size - prevents entities from growing too large.
    /// </summary>
    public const float DEFAULT_MAX_SIZE = 3.0f;

    /// <summary>
    /// Floor for runtime scale multiplier — prevents invisible/degenerate shapes.
    /// </summary>
    private const float MIN_RUNTIME_MULTIPLIER = 0.01f;

    // --- REQUIRED: Size Attribute ---
    [Export, RequiredExport]
    public StatAttribute SizeAttribute { get; set; } = null!;

    // --- Configurable Size Bounds ---

    /// <summary>The smallest the body gets. A size stat under this (times any runtime multiplier) is clamped to it,
    /// with no warning.</summary>
    [Export] public float MinSize { get; set; } = DEFAULT_MIN_SIZE;

    /// <summary>The largest the body gets. A size stat over this (times any runtime multiplier) is clamped to it,
    /// with no warning.</summary>
    [Export] public float MaxSize { get; set; } = DEFAULT_MAX_SIZE;

    /// <summary>
    /// If true, the whole body grows about its own origin: each shape and the visual root also move out in step with
    /// their scale, whatever nodes sit between them and the body, so feet that stand on the origin stay on the floor.
    /// The nodes between are read once, at initialization, and never moved. If false, each shape grows about its own
    /// centre.
    /// </summary>
    [Export] public bool GrowFromOrigin { get; set; }

    /// <summary>
    /// Parent nodes whose descendants should NOT be scaled.
    /// Use this to exclude entire branches (e.g., a detection or interaction sub-area).
    /// </summary>
    [Export] public GCol.Array<Node>? ExcludedParents { get; set; }

    /// <summary>
    /// Specific collision shapes that should NOT be scaled.
    /// Use this for fine-grained control over individual shapes.
    /// </summary>
    [Export] public GCol.Array<CollisionShape3D>? ExcludedShapes { get; set; }

    /// <summary>
    /// Optional visual root to scale along with collision shapes.
    /// </summary>
    [Export] public Node3D? VisualRoot { get; set; }

    private StatController? _stats;
    private List<ScalableShapeEntry> _scalableShapes = new();
    private Vector3 _baseVisualScale = Vector3.One;
    private Vector3 _baseVisualPosition;
    private Vector3 _visualPivot;
    private float _runtimeScaleMultiplier = 1f;
    private float _appliedScale = 1f;

    /// <summary>
    /// A collision shape, its cached base scale and position, and <paramref name="Pivot"/>: the body's origin as the
    /// shape's parent sees it.
    /// </summary>
    public readonly record struct ScalableShapeEntry(
        CollisionShape3D Shape, Vector3 BaseScale, Vector3 BasePosition, Vector3 Pivot);

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    public override void _Ready()
    {
        base._Ready();
        this.ValidateRequiredExports();
    }

    // --- Component Interface ---

    public bool Initialize(IBlackboard bb)
    {
        // Validate required SizeAttribute is configured
        if (SizeAttribute == null)
        {
            JmoLogger.Error(this, "EntitySizeController: SizeAttribute is required but not configured!");
            return false;
        }

        // Get StatController from Blackboard (required)
        if (!bb.TryGet(BBDataSig.Stats, out _stats) || _stats == null)
        {
            JmoLogger.Error(this, "EntitySizeController requires StatController in Blackboard!");
            return false;
        }

        // Get agent root for collision shape discovery (optional)
        bb.TryGet(BBDataSig.Agent, out Node agent);
        if (agent != null)
        {
            _scalableShapes = DiscoverScalableShapesWithBaseScales(agent, ExcludedParents, ExcludedShapes);

            if (_scalableShapes.Count > 0)
            {
                JmoLogger.Debug(this, $"[Collision] Discovered {_scalableShapes.Count} collision shapes to scale");
            }

            // [POOL:DIAG] Log discovered shapes and their base scales
            foreach (var entry in _scalableShapes)
            {
                var queued = entry.Shape.IsQueuedForDeletion();
                JmoLogger.Debug(this,
                    $"[POOL:DIAG] ESC.Init shape={entry.Shape.Name} baseScale=({entry.BaseScale.X:F3},{entry.BaseScale.Y:F3},{entry.BaseScale.Z:F3}) " +
                    $"queuedForDeletion={queued} frame={Engine.GetProcessFrames()}");
            }
        }

        // Cache visual base scale
        if (VisualRoot != null)
        {
            _baseVisualScale = VisualRoot.Scale;
            _baseVisualPosition = VisualRoot.Position;
            _visualPivot = agent != null && agent.IsAncestorOf(VisualRoot)
                ? OriginSeenByParent(VisualRoot, agent)
                : Vector3.Zero;
        }

        // Subscribe to size changes
        FollowStat(_stats);

        // Apply initial size
        var currentSize = _stats.GetStatValue<float>(SizeAttribute, 1.0f);
        ApplyScale(currentSize);

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize() { }

    public Node GetUnderlyingNode() => this;

    // --- Runtime Scale Multiplier ---

    /// <summary>
    /// Current runtime scale multiplier — ONE factor of the composed size, pre-clamp. Useful for
    /// inspecting or re-applying the runtime factor itself. NOT the value to scale an external
    /// visual by: it excludes the stat-driven base size and the [MinSize, MaxSize] clamp, so a
    /// consumer multiplying its own base by this diverges silently whenever the product clamps or
    /// the size stat is not 1.0. Use <see cref="AppliedScale"/> for lockstep scaling.
    /// </summary>
    public float RuntimeScaleMultiplier => _runtimeScaleMultiplier;

    /// <summary>
    /// The composed, post-clamp scale factor actually written to the collision shapes and the
    /// visual root on the last <c>ApplyScale</c> — statSize × runtimeScaleMultiplier, clamped to
    /// [MinSize, MaxSize]. This is the value external visuals (status overlays, attached VFX) must
    /// multiply their own base scale by to stay in lockstep with the entity.
    /// </summary>
    public float AppliedScale => _appliedScale;

    /// <summary>
    /// Sets a runtime scale multiplier that composes with the stat-driven base size.
    /// Used by external systems (e.g., health-driven scaling) without modifying the stat.
    /// Final size = statSize × runtimeScaleMultiplier, clamped to [MinSize, MaxSize].
    /// </summary>
    public void SetRuntimeScaleMultiplier(float multiplier)
    {
        _runtimeScaleMultiplier = Mathf.Clamp(multiplier, MIN_RUNTIME_MULTIPLIER, MaxSize);
        var currentSize = _stats?.GetStatValue<float>(SizeAttribute, 1.0f) ?? 1.0f;

        JmoLogger.Debug(this,
            $"[POOL:DIAG] ESC.SetRuntimeScaleMultiplier mult={_runtimeScaleMultiplier:F3} statSize={currentSize:F3} " +
            $"shapeCount={_scalableShapes.Count} frame={Engine.GetProcessFrames()}");

        ApplyScale(currentSize);
    }

    // --- Size Change Handler ---

    private void OnSizeChanged(Variant newValue)
    {
        if (newValue.VariantType == Variant.Type.Float)
        {
            ApplyScale(newValue.AsSingle());
        }
    }

    private void ApplyScale(float sizeMultiplier)
    {
        var clampedSize = SizeScalingUtils.ClampSize(
            sizeMultiplier * _runtimeScaleMultiplier, MinSize, MaxSize);
        _appliedScale = clampedSize;

        // Scale all discovered collision shapes (skip invalid/dying shapes as defense-in-depth)
        foreach (var entry in _scalableShapes)
        {
            if (!GodotObject.IsInstanceValid(entry.Shape) || entry.Shape.IsQueuedForDeletion())
            {
                continue;
            }
            entry.Shape.Scale = SizeScalingUtils.ApplyScale(entry.BaseScale, clampedSize);
            MoveOut(entry.Shape, entry.BasePosition, entry.Pivot, clampedSize);
        }

        // Scale visual root
        if (VisualRoot != null)
        {
            VisualRoot.Scale = SizeScalingUtils.ApplyScale(_baseVisualScale, clampedSize);
            MoveOut(VisualRoot, _baseVisualPosition, _visualPivot, clampedSize);
        }
    }

    // A node on the body's origin does not move, so its position stays free for whoever else drives it.
    // Written so that a size of one gives back the base position exactly.
    private void MoveOut(Node3D node, Vector3 basePosition, Vector3 pivot, float size)
    {
        if (!GrowFromOrigin || basePosition.IsEqualApprox(pivot)) { return; }

        node.Position = SizeScalingUtils.ApplyScale(basePosition, size) + (pivot * (1f - size));
    }

    // The root's origin in the space of the node's parent. A parent scaled to nothing has no such point.
    private static Vector3 OriginSeenByParent(Node3D node, Node root)
    {
        var parentInRoot = Transform3D.Identity;
        for (var ancestor = node.GetParent(); ancestor != null && ancestor != root; ancestor = ancestor.GetParent())
        {
            if (ancestor is Node3D spatial) { parentInRoot = spatial.Transform * parentInRoot; }
        }

        return parentInRoot.Basis.Determinant() == 0f ? Vector3.Zero : parentInRoot.AffineInverse().Origin;
    }

    // --- Cleanup ---

    private void FollowStat(StatController? source)
        => this.RebindWhileInTree<StatController, Action<Variant>>(source, OnSizeChanged,
            (s, h) => s.Subscribe(SizeAttribute, h), (s, h) => s.Unsubscribe(SizeAttribute, h));

    /// <summary>
    /// Resets the controller state for pool reuse. Called automatically via IPoolResetable.
    /// CRITICAL: Unsubscribes from stat changes to prevent subscription leaks.
    /// Without this, each pool reactivation would add another subscription,
    /// causing cumulative scale corruption (scale applied N times after N cycles).
    /// </summary>
    public void OnPoolReset()
    {
        JmoLogger.Debug(this,
            $"[POOL:DIAG] ESC.OnPoolReset START shapeCount={_scalableShapes.Count} " +
            $"runtimeMult={_runtimeScaleMultiplier:F3} frame={Engine.GetProcessFrames()}");

        // 1. Unsubscribe from stat changes (CRITICAL: prevents subscription leak)
        if (_stats != null && SizeAttribute != null)
        {
            FollowStat(null);
        }

        // 2. Restore scaled nodes to base before clearing cache
        foreach (var entry in _scalableShapes)
        {
            if (GodotObject.IsInstanceValid(entry.Shape))
            {
                entry.Shape.Scale = entry.BaseScale;
                MoveOut(entry.Shape, entry.BasePosition, entry.Pivot, 1f);
            }
        }
        if (VisualRoot != null && GodotObject.IsInstanceValid(VisualRoot))
        {
            VisualRoot.Scale = _baseVisualScale;
            MoveOut(VisualRoot, _baseVisualPosition, _visualPivot, 1f);
        }

        // 3. Clear cached state
        _scalableShapes.Clear();
        _baseVisualScale = Vector3.One;
        _baseVisualPosition = Vector3.Zero;
        _visualPivot = Vector3.Zero;
        _runtimeScaleMultiplier = 1f;
        _appliedScale = 1f;

        // 4. Clear references
        _stats = null;

        // 5. Reset initialization flag
        IsInitialized = false;

        JmoLogger.Debug(this,
            $"[POOL:DIAG] ESC.OnPoolReset END shapeCount={_scalableShapes.Count} runtimeMult={_runtimeScaleMultiplier:F3}");
    }

    #region Static Discovery Methods

    /// <summary>
    /// Discovers all CollisionShape3D nodes in the hierarchy that should be scaled.
    /// Filters out sensor ranges, ExcludedParents (entire branches) and ExcludedShapes (individual shapes).
    /// </summary>
    /// <param name="root">The root node to search from.</param>
    /// <param name="excludedParents">Parent nodes whose descendants should be excluded.</param>
    /// <param name="excludedShapes">Specific shapes to exclude.</param>
    /// <returns>List of collision shapes that should be scaled.</returns>
    public static List<CollisionShape3D> DiscoverScalableShapes(
        Node root,
        GCol.Array<Node>? excludedParents,
        GCol.Array<CollisionShape3D>? excludedShapes)
    {
        var result = new List<CollisionShape3D>();
        var allShapes = root.GetChildrenOfType<CollisionShape3D>(includeSubChildren: true);

        foreach (var shape in allShapes)
        {
            // Skip shapes pending QueueFree — prevents pool return/re-acquire race condition
            // where old (shrunken) shapes from FreeDynamicChildren haven't been freed yet
            if (shape.IsQueuedForDeletion())
            {
                JmoLogger.Warning(typeof(EntitySizeController),
                    $"[POOL:DIAG] DiscoverScalableShapes SKIPPED QueueFree'd shape: {shape.Name}");
                continue;
            }

            // Skip if shape is explicitly excluded
            if (excludedShapes != null && excludedShapes.Contains(shape))
            {
                continue;
            }

            // Skip if any ancestor is a sensor or in ExcludedParents
            if (IsOutsideTheBody(shape, excludedParents))
            {
                continue;
            }

            result.Add(shape);
        }

        return result;
    }

    /// <summary>
    /// Discovers all scalable collision shapes and caches their base scales.
    /// </summary>
    /// <param name="root">The root node to search from.</param>
    /// <param name="excludedParents">Parent nodes whose descendants should be excluded.</param>
    /// <param name="excludedShapes">Specific shapes to exclude.</param>
    /// <returns>List of shapes with their cached base scales.</returns>
    public static List<ScalableShapeEntry> DiscoverScalableShapesWithBaseScales(
        Node root,
        GCol.Array<Node>? excludedParents,
        GCol.Array<CollisionShape3D>? excludedShapes)
    {
        var shapes = DiscoverScalableShapes(root, excludedParents, excludedShapes);
        var result = new List<ScalableShapeEntry>(shapes.Count);

        foreach (var shape in shapes)
        {
            result.Add(new ScalableShapeEntry(shape, shape.Scale, shape.Position, OriginSeenByParent(shape, root)));
        }

        return result;
    }

    /// <summary>
    /// Whether <paramref name="node"/> sits below a sensor or below one of the excluded parents.
    /// </summary>
    private static bool IsOutsideTheBody(Node node, GCol.Array<Node>? excludedParents)
    {
        for (var ancestor = node.GetParent(); ancestor != null; ancestor = ancestor.GetParent())
        {
            if (ancestor is IAISensor3D || excludedParents?.Contains(ancestor) == true)
            {
                return true;
            }
        }

        return false;
    }

    #endregion
}
