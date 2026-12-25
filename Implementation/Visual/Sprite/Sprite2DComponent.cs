namespace Jmodot.Implementation.Visual.Sprite;

using Core.Visual.Sprite;
using Godot;

/// <summary>
/// A concrete implementation of ISpriteComponent using Godot's built-in Sprite2D node.
/// </summary>
[GlobalClass]
public partial class Sprite2DComponent : Sprite2D, ISpriteComponent
{
    // GetRect answers one frame or region of the sheet, and a 1x1 rect with no texture.
    public float GetSpriteHeight() => Texture == null ? 0f : GetRect().Size.Y * Scale.Y;
    public float GetSpriteHalfHeight() => GetSpriteHeight() / 2f;
    public float GetSpriteWidth() => Texture == null ? 0f : GetRect().Size.X * Scale.X;
    public Node GetUnderlyingNode() => this;
}
