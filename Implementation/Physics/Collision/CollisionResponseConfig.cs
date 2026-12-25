namespace Jmodot.Implementation.Physics.Collision;

using Godot;
using Jmodot.Core.Identification;
using Attr = Jmodot.Core.Stats.Attribute;
using GCol = Godot.Collections;

/// <summary>
/// Authored per-archetype collision-response configuration. Pure data: a designer assigns
/// Category-keyed responses, physics strategies, and post-bounce stat modifiers on a
/// <c>.tres</c>; <see cref="CollisionResponderComponent3D"/> reads it via <c>[Export]</c> and builds a
/// <see cref="CollisionResponderCore"/> from these fields plus a runtime-resolved stat provider.
///
/// Replaces the authored surface of the legacy <c>UnifiedCollisionFactory</c> — all twelve
/// exports carry over verbatim.
/// </summary>
[GlobalClass, Tool]
public partial class CollisionResponseConfig : Resource
{
    [ExportGroup("Collision Responses")]
    [Export] public GCol.Array<CategoryResponseMapping> CategoryResponses { get; set; } = new();

    /// <summary>What happens on a contact no mapping covers. Empty means the object is destroyed.</summary>
    [Export] public BaseCollisionResponse? DefaultResponse { get; set; }

    [ExportGroup("Normal Fallback")]
    [Export] public bool UseNormalFallback { get; set; } = true;
    [Export] public Category? GroundCategory { get; set; }
    [Export] public Category? WallCategory { get; set; }

    /// <summary>How a Bounce response moves the object.</summary>
    [ExportGroup("Physics Strategies")]
    [Export] public ImpactCollisionStrategy? BounceStrategy { get; set; }

    /// <summary>How a Pierce response moves the object.</summary>
    [Export] public PiercePhysicsStrategy? PierceStrategy { get; set; }

    /// <summary>How a Slide response moves the object.</summary>
    [Export] public SlidePhysicsStrategy? SlideStrategy { get; set; }

    [ExportGroup("Post-Bounce Modifiers")]
    [Export] public Attr? GravityScaleAttribute { get; set; }
    [Export(PropertyHint.Range, "0.1,5,0.1")] public float PostBounceGravityMultiplier { get; set; } = 1f;
    [Export] public Attr? BounceSpeedAttribute { get; set; }

    [ExportGroup("Layer Filtering")]
    [Export(PropertyHint.Layers3DPhysics)]
    public uint ExemptLayers { get; set; } = 0;
}
