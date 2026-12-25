namespace Jmodot.Core.Visual.Animation.Sprite;

using Godot;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// Defines a specific visual item (Sword, Hat, Body Type).
/// Supports unique prefabs, texture swaps, and sprite sheet row selection.
/// </summary>
[GlobalClass, Tool]
public partial class VisualItemData : Resource
{
    /// <summary>A name for this item, shown in log messages when it cannot be equipped properly.</summary>
    [Export, RequiredExport] public string Id { get; set; } = null!;

    /// <summary>
    /// The scene to instantiate. Must contain an IAnimComponent (AnimationPlayer).
    /// </summary>
    [ExportGroup("Core")]
    [Export, RequiredExport] public PackedScene Prefab { get; set; } = null!;

    /// <summary>
    /// Optional: Swaps the texture of the first found Sprite2D.
    /// Use this for reskins (e.g. Blue Hat vs Red Hat) sharing the same Prefab.
    /// </summary>
    [ExportGroup("Overrides")]
    [Export] public Texture2D? TextureOverride { get; set; }

    /// <summary>
    /// Optional: Forces the Sprite to use a specific vertical row (Y).
    /// Use this for Sprite Sheets where Rows = Items and Columns = Animation Frames.
    /// Set to -1 to disable. Range max is conservative (31) — bump if a sheet
    /// genuinely exceeds it; the value is checked against actual row count by Sprite.
    /// NOTE: Your AnimationPlayer must ONLY key 'frame_coords:x', not the full vector.
    /// </summary>
    [Export(PropertyHint.Range, "-1,31,1")] public int SpriteSheetRowOverride { get; set; } = -1;

    /// <summary>
    /// Optional: Tints the sprite (e.g. Dye system).
    /// </summary>
    [Export] public Color ModulateOverride { get; set; } = Colors.White;

    /// <summary>
    /// Optional: Explicit rig declaring which prefab nodes are visual parts, with
    /// per-part PartId/Tags and per-binding override gates. When set, VisualSlotNode
    /// uses these bindings to produce typed handles and route overrides. When null,
    /// the slot falls back to a recursive sprite walk (tagless, partless handles)
    /// and applies overrides to the first sprite found.
    /// </summary>
    [Export] public VisualRig? Rig { get; set; }
}
