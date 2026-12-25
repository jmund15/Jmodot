namespace Jmodot.Implementation.Visual.Sprite;

using Godot;

/// <summary>
/// One component's contribution to an entity sprite's transform: a scale multiplier, an offset in
/// sprite pixels and a tilt about the sprite's facing axis. Submitted to <see cref="SpritePoseLayers"/>,
/// which composes every live layer into the one write each sprite receives per frame.
/// </summary>
public readonly record struct SpritePoseLayer(Vector2 Scale, Vector2 Offset, float TiltDegrees)
{
    /// <summary>The layer that changes nothing.</summary>
    public static readonly SpritePoseLayer Identity = new(Vector2.One, Vector2.Zero, 0f);
}
