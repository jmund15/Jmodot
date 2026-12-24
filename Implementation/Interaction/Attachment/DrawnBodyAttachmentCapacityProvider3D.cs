namespace Jmodot.Implementation.Interaction.Attachment;

using Godot;
using Jmodot.Core.Stats;
using Jmodot.Implementation.Visual;
using Jmodot.Implementation.Visual.Sprite;

/// <summary>
/// Capacity derived from how much body the host's art draws, so a big creature carries many riders and a small one few,
/// with nothing authored per creature. A host that grows carries more; a pose changes nothing.
/// </summary>
[GlobalClass, Tool]
public partial class DrawnBodyAttachmentCapacityProvider3D : AttachmentCapacityProvider3D
{
    /// <summary>Rider footprint carried per square metre of the body's usual picture. Blank space around the art does not count.</summary>
    [Export] public float FootprintPerSquareMeter { get; private set; } = 4f;

    /// <summary>The least any body carries, however small it is drawn.</summary>
    [Export] public float MinimumFootprint { get; private set; } = 1f;

    /// <summary>
    /// Whole footprint units only: a body with room for two and a half carries two. A host whose art cannot be read
    /// carries the minimum.
    /// </summary>
    public override float GetCapacity(VisualBounds3D bounds, IStatProvider? stats, Node? owner)
    {
        var area = owner is Node3D entity ? DrawnBody.Of(entity).UsualArea : 0f;
        return Mathf.Max(Mathf.Floor(area * this.FootprintPerSquareMeter), this.MinimumFootprint);
    }
}
