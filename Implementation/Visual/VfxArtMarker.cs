namespace Jmodot.Implementation.Visual;

using Godot;
using Jmodot.Core.Visual.Effects;

/// <summary>
/// Composed capability marker: a direct child of effect art (an energy sprite, or a cue root whose sprites are all
/// effect art) makes the pixel contract read that sprite, or every sprite under that root, as VFX. Instance
/// <c>Visual/vfx_art_marker.tscn</c>; it holds no data and runs no code, so the sprite's own script and animation stay untouched.
/// </summary>
[GlobalClass, Tool]
public partial class VfxArtMarker : Node, IVfxNode
{
}
