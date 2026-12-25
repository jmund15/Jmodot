namespace Jmodot.Implementation.Visual.Sprite;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Components;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Visual.Sprite;
using GCol = Godot.Collections;

/// <summary>
/// The single writer of an entity's sprite scale, offset and rotation. Components submit one
/// <see cref="SpritePoseLayer"/> each (attack poses, the hit squash, hit reactions) and this node
/// composes every live layer into one write per sprite per frame, so no two components can fight
/// over a property or wipe each other's contribution.
/// </summary>
/// <remarks>
/// <para>
/// The sprite set is the top-most sprites under the entity: scale inherits down the transform chain,
/// so a sprite nested under another tracked sprite would deform twice. Rest values are captured at
/// resolve; the last layer to end restores them and stops processing, and so does leaving play. A layer
/// ends with <see cref="Clear"/> or when its owner leaves play. Processes after its submitters (higher process priority), so a layer set this frame is
/// composed this frame.
/// </para>
/// <para>
/// With <see cref="SpriteRoot"/> set the set follows that subtree instead of the entity: a child entering or
/// leaving the root marks the set stale, and the next frame restores the old sprites' rest, resolves again and
/// captures rest from the new sprites, which this writer has never posed.
/// </para>
/// </remarks>
[GlobalClass, Tool]
public partial class SpritePoseLayers : Node, IComponent
{
    /// <summary>
    /// Narrowing override: compose onto ONLY these sprites instead of every top-most sprite on the
    /// entity. Entries must be <c>SpriteBase3D</c>; one bad entry disables the writer rather than
    /// silently posing the remainder.
    /// </summary>
    // A field, not a property: node-reference exports on properties deserialize empty when a
    // scene is instantiated at runtime, and most posed entities are spawned.
    [Export] public GCol.Array<Node> Sprites = new();

    /// <summary>
    /// Compose onto the top-most sprites under this node and follow its children as they come and go, instead
    /// of every sprite on the entity. Leave empty for the whole entity. Set it to scope the writer to one
    /// visual slot (the body) so hand and held-item sprites stay at rest. Mutually exclusive with
    /// <see cref="Sprites"/>: an explicit list is a fixed set, a root is a live one. A root with no sprite
    /// yet is legal.
    /// </summary>
    [Export] public Node? SpriteRoot;

    private readonly SpriteTargetSet3D _targets = new();
    private readonly List<Vector3> _restScales = new();
    private readonly List<Vector2> _restOffsets = new();
    private readonly List<Quaternion> _restRotations = new();
    private readonly NodeClaims<SpritePoseLayer> _layers;
    private readonly List<SpritePoseLayer> _scratch = new();
    private bool _resolved;
    private bool _stale;
    private bool _refused;
    private bool _reportedNoSprite;
    private bool _rotationWritten;

    public SpritePoseLayers()
    {
        _layers = new NodeClaims<SpritePoseLayer>(this);
        _layers.Changed += OnLayersChanged;
    }

    /// <summary>The sprites this writer composes onto; empty until resolved.</summary>
    public IReadOnlyList<SpriteBase3D> ResolvedSprites => _targets.Resolved;

    public bool IsInitialized { get; private set; }

    public event Action Initialized = delegate { };

    public override string[] _GetConfigurationWarnings()
    {
        string[] problems = [.. ConfigWarnings.SetupFaults(this), .. SpriteTargetSet3D.DescribeExplicitListProblems(Sprites)];
        if (SpriteRoot == null || Sprites.Count == 0) { return problems; }

        return problems.Append("SpriteRoot and Sprites are both set; choose one.").ToArray();
    }

    public override void _EnterTree()
    {
        base._EnterTree();
        WatchRoot();
        if (_resolved && SpriteRoot != null) { MarkStale(); }
    }

    public override void _Ready()
    {
        SetProcess(false);
        if (Engine.IsEditorHint()) { return; }
        ProcessPriority = 100;
        CallDeferred(MethodName.EnsureResolved);
    }

    public bool Initialize(IBlackboard bb)
    {
        EnsureResolved();
        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize() { }

    public Node GetUnderlyingNode() => this;

    /// <summary>
    /// Submits or replaces the layer owned by <paramref name="owner"/>, held until <see cref="Clear"/> or until
    /// the owner leaves play. A no-op when no sprite resolved.
    /// </summary>
    /// <exception cref="InvalidOperationException">The owner or this writer is outside the tree, or inside a
    /// body that is leaving play.</exception>
    public void Set(Node owner, SpritePoseLayer layer)
    {
        EnsureResolved();
        if (_targets.IsEmpty) { return; }

        _layers.Hold(owner, layer);
        SetProcess(true);
    }

    /// <summary>Withdraws the layer owned by <paramref name="owner"/>. The last clear writes rest once and stops processing.</summary>
    public void Clear(Node owner) => _layers.Release(owner);

    /// <summary>The layer submitted by <paramref name="owner"/>, or <see cref="SpritePoseLayer.Identity"/> when absent.</summary>
    public SpritePoseLayer LayerOf(Node owner)
        => _layers.TryGet(owner, out var layer) ? layer : SpritePoseLayer.Identity;

    /// <summary>The scale <paramref name="sprite"/> has before any pose: its own scale while nothing poses it.</summary>
    public Vector3 RestScaleOf(SpriteBase3D sprite)
    {
        if (_layers.Count > 0)
        {
            for (var i = 0; i < _targets.Resolved.Count && i < _restScales.Count; i++)
            {
                if (_targets.Resolved[i] == sprite) { return _restScales[i]; }
            }
        }

        return sprite.Scale;
    }

    public override void _Process(double delta)
    {
        if (_stale) { EnsureResolved(); }
        if (_layers.Count == 0)
        {
            SetProcess(false);
            return;
        }

        _scratch.Clear();
        _scratch.AddRange(_layers.Values);

        var tilted = _scratch.Exists(static layer => layer.TiltDegrees != 0f);
        for (var i = 0; i < _targets.Resolved.Count; i++)
        {
            var sprite = _targets.Resolved[i];
            if (!IsInstanceValid(sprite)) { continue; }

            var composed = Compose(_restScales[i], _restOffsets[i], _restRotations[i], sprite.Axis, _scratch);
            sprite.Scale = composed.Scale;
            sprite.Offset = composed.Offset;
            if (tilted || _rotationWritten) { sprite.Quaternion = composed.Rotation; }
        }

        _rotationWritten = tilted;
    }

    public override void _ExitTree()
    {
        foreach (var owner in _layers.Owners.ToList()) { _layers.Release(owner); }

        SetProcess(false);
        WriteRest();
        base._ExitTree();
    }

    private void OnLayersChanged()
    {
        if (_layers.Count > 0) { return; }

        SetProcess(false);
        WriteRest();
    }

    /// <summary>
    /// Composes the live layers onto one sprite's rest: scales multiply, offsets add, tilts sum into a
    /// single rotation about <paramref name="facingAxis"/> applied after the rest rotation, so an iso-tilt
    /// in the sprite basis survives. Rotations about one axis commute, so layer order never matters.
    /// </summary>
    internal static (Vector3 Scale, Vector2 Offset, Quaternion Rotation) Compose(
        Vector3 restScale, Vector2 restOffset, Quaternion restRotation, Vector3.Axis facingAxis,
        IReadOnlyList<SpritePoseLayer> layers)
    {
        var scale = Vector2.One;
        var offset = Vector2.Zero;
        var tiltDegrees = 0f;
        foreach (var layer in layers)
        {
            scale *= layer.Scale;
            offset += layer.Offset;
            tiltDegrees += layer.TiltDegrees;
        }

        var rotation = tiltDegrees == 0f
            ? restRotation
            : restRotation * new Quaternion(AxisVector(facingAxis), Mathf.DegToRad(tiltDegrees));
        return (new Vector3(restScale.X * scale.X, restScale.Y * scale.Y, restScale.Z), restOffset + offset, rotation);
    }

    private static Vector3 AxisVector(Vector3.Axis axis) => axis switch
    {
        Vector3.Axis.X => Vector3.Right,
        Vector3.Axis.Y => Vector3.Up,
        _ => Vector3.Back,
    };

    private void WatchRoot()
    {
        if (Engine.IsEditorHint() || SpriteRoot == null || !IsInstanceValid(SpriteRoot)) { return; }

        this.BindWhileInTree<Node, Node.ChildEnteredTreeEventHandler>(SpriteRoot, OnRootChildChanged,
            static (r, h) => r.ChildEnteredTree += h, static (r, h) => r.ChildEnteredTree -= h);
        this.BindWhileInTree<Node, Node.ChildExitingTreeEventHandler>(SpriteRoot, OnRootChildChanged,
            static (r, h) => r.ChildExitingTree += h, static (r, h) => r.ChildExitingTree -= h);
    }

    private void OnRootChildChanged(Node child) => MarkStale();

    private void MarkStale()
    {
        _stale = true;
        SetProcess(true);
    }

    private void EnsureResolved()
    {
        if (_refused || (_resolved && !_stale) || !IsInstanceValid(this) || !IsInsideTree()) { return; }

        if (_resolved)
        {
            WriteRest();
            _targets.Clear();
        }

        _stale = false;
        if (!ResolveTargets()) { return; }

        _resolved = true;
        _restScales.Clear();
        _restOffsets.Clear();
        _restRotations.Clear();
        foreach (var sprite in _targets.Resolved)
        {
            _restScales.Add(sprite.Scale);
            _restOffsets.Add(sprite.Offset);
            _restRotations.Add(sprite.Quaternion);
        }
    }

    /// <remarks>
    /// A bad <see cref="SpriteRoot"/> or <see cref="Sprites"/> configuration disables the writer with a single
    /// <c>Error</c>: <see cref="Set"/> then does nothing, and the log line is the runtime rung beside
    /// <see cref="_GetConfigurationWarnings"/>. An entity with no sprite to derive is legal and logs <c>Info</c>.
    /// </remarks>
    private bool ResolveTargets()
    {
        if (SpriteRoot != null && Sprites.Count > 0)
        {
            _refused = true;
            JmoLogger.Error(this, "Sprite poses disabled — SpriteRoot and Sprites are both set; choose one.");
            return false;
        }

        if (SpriteRoot != null)
        {
            _targets.TryResolveFrom(SpriteRoot, SpriteTargetScope.TopMost, out _);
            return true;
        }

        if (Sprites.Count > 0)
        {
            if (_targets.TryResolveExplicit(Sprites, out var listError)) { return true; }

            _refused = true;
            JmoLogger.Error(this, $"Sprite poses disabled — {listError}");
            return false;
        }

        var root = Owner ?? GetParent();
        if (root == null)
        {
            JmoLogger.Error(this, "Sprite poses disabled — the writer has no entity root to derive sprites from.");
            return false;
        }

        if (_targets.TryResolveFrom(root, SpriteTargetScope.TopMost, out var deriveError)) { return true; }

        // A mesh-bodied entity has nothing to pose; the next submission looks again for a late sprite.
        if (!_reportedNoSprite)
        {
            _reportedNoSprite = true;
            JmoLogger.Info(this, $"Nothing to pose — {deriveError}");
        }
        return false;
    }

    private void WriteRest()
    {
        for (var i = 0; i < _targets.Resolved.Count && i < _restScales.Count; i++)
        {
            var sprite = _targets.Resolved[i];
            if (!IsInstanceValid(sprite)) { continue; }

            sprite.Scale = _restScales[i];
            sprite.Offset = _restOffsets[i];
            if (_rotationWritten) { sprite.Quaternion = _restRotations[i]; }
        }

        _rotationWritten = false;
    }
}
