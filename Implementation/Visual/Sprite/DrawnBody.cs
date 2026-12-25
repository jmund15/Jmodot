namespace Jmodot.Implementation.Visual.Sprite;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
/// What an entity's art shows on screen, read from the pixels: how much body is drawn, and where on it a point falls.
/// <see cref="EntityVisualBounds3D"/> answers with the whole frame, blank margin included; this answers with the body.
/// </summary>
/// <remarks>
/// The answer follows the art live. The body is the largest visible sprite the entity's own scene authored, so art added
/// at runtime (an ice shell, a health bar, a rider) is never mistaken for it. Every position is read through that sprite's
/// current transform, so a body that moves, squashes, flips or grows carries its points with it. Pixels are read once per
/// sheet or clip.
/// </remarks>
public sealed class DrawnBody
{
    private static readonly ConditionalWeakTable<Node3D, DrawnBody> Bodies = new();

    private readonly List<SpriteBase3D> _sprites = new();
    // Read once, and past any pose the body holds then: a pose writes the sprite's own scale, growth scales a parent.
    private readonly Dictionary<SpriteBase3D, Vector3> _restScales = new();
    private readonly List<(SpriteBase3D Sprite, DrawnShape Shape)> _looks = new();
    private SpriteBase3D? _current;

    private DrawnBody(Node3D entity) => this.CollectSprites(entity);

    /// <summary>The drawn body of <paramref name="entity"/>, remembered for as long as its sprites live.</summary>
    public static DrawnBody Of(Node3D entity)
    {
        var body = Bodies.GetValue(entity, static key => new DrawnBody(key));
        if (body._sprites.Count == 0 || body._sprites.Exists(static sprite => !GodotObject.IsInstanceValid(sprite)))
        {
            body.CollectSprites(entity);
        }

        return body;
    }

    /// <summary>
    /// Reads every picture the sprites of <paramref name="scene"/> can draw, so that no copy of it pays for the read
    /// later. For a kind that will first be built in the middle of a fight; it builds and frees one copy.
    /// </summary>
    public static void ReadAhead(PackedScene scene)
    {
        var copy = scene.Instantiate();
        foreach (var sprite in copy.GetChildrenOfType<SpriteBase3D>(includeSubChildren: true))
        {
            foreach (var _ in DrawnShape.AllOf(sprite)) { }
        }

        copy.Free();
    }

    /// <summary>
    /// Square metres the body usually takes: the middle size of all the pictures and clips it can show, each at the
    /// scale its sprite rested at when this body was first read, grown or shrunk as the nodes above it are. No pose changes it.
    /// 0 when the entity has no readable art.
    /// </summary>
    public float UsualArea
    {
        get
        {
            if (this._looks.Count == 0)
            {
                foreach (var sprite in this._sprites)
                {
                    foreach (var shape in DrawnShape.AllOf(sprite)) { this._looks.Add((sprite, shape)); }
                }
            }

            if (this._looks.Count == 0) { return 0f; }

            var areas = this._looks.ConvertAll(look => this.RestAreaOf(look.Sprite, look.Shape));
            areas.Sort();
            return areas[areas.Count / 2];
        }
    }

    private float RestAreaOf(SpriteBase3D sprite, DrawnShape shape)
    {
        var above = sprite.GetParent() is Node3D parent ? parent.GlobalBasis : Basis.Identity;
        var turned = above * new Basis(sprite.Quaternion);
        var rest = this._restScales[sprite];
        var (up, restUp) = sprite.Axis == Vector3.Axis.Y ? (turned.Z, rest.Z) : (turned.Y, rest.Y);
        return shape.PixelsPerFrame * sprite.PixelSize * sprite.PixelSize
            * turned.X.Length() * Mathf.Abs(rest.X) * up.Length() * Mathf.Abs(restUp);
    }

    /// <summary>
    /// The world position of the drawn pixel nearest <paramref name="spot"/>, and the axes the body is drawn along: X is
    /// screen right, Y screen up, Z toward the viewer, each of unit length. False when the entity shows no readable art.
    /// </summary>
    /// <param name="spot">A place on the body: (0, 0) is its middle, 1 is as far as the body reaches right or up.</param>
    /// <param name="mirrored">True when the body faces the other way from the one <paramref name="spot"/> was written for.</param>
    public bool TryFindPoint(Vector2 spot, bool mirrored, out Vector3 point, out Basis axes)
    {
        point = Vector3.Zero;
        axes = Basis.Identity;
        if (!this.TryPick(out var sprite, out var shape)) { return false; }

        // The shape is kept as the texture draws it, so a flipped sprite is asked for the opposite side.
        var drawnSpot = new Vector2(
            mirrored != sprite.FlipH ? -spot.X : spot.X,
            sprite.FlipV ? -spot.Y : spot.Y);
        var pixel = shape.NearestDrawn(shape.Centre + (drawnSpot * shape.Reach));
        var drawn = new Vector2(sprite.FlipH ? -pixel.X : pixel.X, sprite.FlipV ? -pixel.Y : pixel.Y);
        var offset = sprite.Offset + (sprite.Centered ? Vector2.Zero : shape.FrameSize * 0.5f);
        var metres = (drawn + offset) * sprite.PixelSize;

        var plane = PlaneOf(sprite);
        point = sprite.GlobalPosition + (plane.X * metres.X) + (plane.Y * metres.Y);
        axes = new Basis(plane.X.Normalized(), plane.Y.Normalized(), plane.Z.Normalized());
        return true;
    }

    /// <summary>
    /// The sorting offset <paramref name="art"/> needs to be drawn over this body, never negative. Blended sprites sort by
    /// the corner of their box nearest the viewer, so a wide body otherwise covers a small sprite that sits in front of it.
    /// Two sprites on one body get different offsets, the one lower on screen in front, so their order never flickers.
    /// </summary>
    public float SortingLeadFor(SpriteBase3D art)
    {
        if (!art.IsInsideTree() || art.GetViewport()?.GetCamera3D() is not { } camera) { return 0f; }
        if (!this.TryPick(out var sprite, out _)) { return 0f; }

        var view = camera.GlobalTransform.Basis.Orthonormalized();
        var behind = NearestCorner(sprite, view.Z) + sprite.SortingOffset - NearestCorner(art, view.Z);
        var height = (art.GlobalPosition - sprite.GlobalPosition).Dot(view.Y);
        return Mathf.Max(0f, behind + SortingMargin - (height * SortingPerMetreLower));
    }

    private const float SortingMargin = 0.1f;
    private const float SortingPerMetreLower = 0.02f;

    private static float NearestCorner(SpriteBase3D sprite, Vector3 toViewer)
        => (sprite.GlobalTransform * sprite.GetAabb()).GetSupport(toViewer).Dot(toViewer);

    /// <summary>The sprite's right, up and toward-the-viewer axes in world space, each carrying the sprite's scale.</summary>
    private static Basis PlaneOf(SpriteBase3D sprite)
    {
        var basis = sprite.GlobalTransform.Basis;
        if (sprite.Billboard != BaseMaterial3D.BillboardModeEnum.Disabled && sprite.GetViewport()?.GetCamera3D() is { } camera)
        {
            var scale = basis.Scale;
            var view = camera.GlobalTransform.Basis.Orthonormalized();
            return new Basis(view.X * scale.X, view.Y * scale.Y, view.Z * scale.Z);
        }

        // Axis Y art lies flat in its own XZ plane with the top of the picture at -Z.
        return sprite.Axis == Vector3.Axis.Y
            ? new Basis(basis.X, -basis.Z, basis.Y)
            : basis;
    }

    private static float AreaOf(SpriteBase3D sprite, DrawnShape shape)
    {
        var plane = PlaneOf(sprite);
        return shape.PixelsPerFrame * sprite.PixelSize * sprite.PixelSize * plane.X.Length() * plane.Y.Length();
    }

    private bool TryPick(out SpriteBase3D sprite, out DrawnShape shape)
    {
        sprite = null!;
        shape = null!;
        var largest = 0f;
        foreach (var candidate in this._sprites)
        {
            if (!candidate.IsVisibleInTree()) { continue; }
            if (DrawnShape.Of(candidate) is not { } drawn) { continue; }

            var area = AreaOf(candidate, drawn);
            if (area <= largest) { continue; }

            (sprite, shape, largest) = (candidate, drawn, area);
        }

        if (sprite != null)
        {
            this._current = sprite;
            return true;
        }

        // A clip change can hide one sprite a frame before it shows the next; the last body shown answers for that frame.
        if (this._current == null || !this._current.IsInsideTree()) { return false; }
        if (DrawnShape.Of(this._current) is not { } last) { return false; }

        (sprite, shape) = (this._current, last);
        return true;
    }

    private void CollectSprites(Node3D entity)
    {
        this._sprites.Clear();
        this._current = null;
        var all = new List<SpriteBase3D>(entity.GetChildrenOfType<SpriteBase3D>(includeSubChildren: true));
        // An instanced sub-scene owns its own nodes and a node built in code has no owner, so ownership is what tells the
        // body's art from everything hung on it. An entity built wholly in code has only unowned art, and that is its body.
        this._sprites.AddRange(all.FindAll(sprite => ReferenceEquals(sprite.Owner, entity)));
        if (this._sprites.Count == 0) { this._sprites.AddRange(all); }

        this._looks.Clear();
        var poses = new List<SpritePoseLayers>(entity.GetChildrenOfType<SpritePoseLayers>(includeSubChildren: true));
        foreach (var sprite in this._sprites) { this._restScales.TryAdd(sprite, RestScaleOf(sprite, poses)); }
    }

    private static Vector3 RestScaleOf(SpriteBase3D sprite, List<SpritePoseLayers> poses)
    {
        foreach (var writer in poses)
        {
            var rest = writer.RestScaleOf(sprite);
            if (rest != sprite.Scale) { return rest; }
        }

        return sprite.Scale;
    }
}
