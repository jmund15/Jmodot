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
    /// <summary>What happens per kind of thing hit. The first entry that matches and has a response wins.</summary>
    [ExportGroup("Collision Responses")]
    [Export] public GCol.Array<CategoryResponseMapping> CategoryResponses { get; set; } = new();

    /// <summary>What happens on a contact no mapping covers. Empty means the object is destroyed.</summary>
    [Export] public BaseCollisionResponse? DefaultResponse { get; set; }

    /// <summary>On: a surface that says nothing about what it is counts as ground or wall by the way it faces.</summary>
    [ExportGroup("Normal Fallback")]
    [Export] public bool UseNormalFallback { get; set; } = true;
    /// <summary>The kind an unmarked surface counts as when it faces up. Empty counts it as a wall.</summary>
    [Export] public Category? GroundCategory { get; set; }
    /// <summary>The kind an unmarked surface counts as when it does not face up. Empty leaves it to the default response.</summary>
    [Export] public Category? WallCategory { get; set; }

    /// <summary>How a Bounce response moves the object.</summary>
    [ExportGroup("Physics Strategies")]
    [Export] public ImpactCollisionStrategy? BounceStrategy { get; set; }

    /// <summary>How a Pierce response moves the object.</summary>
    [Export] public PiercePhysicsStrategy? PierceStrategy { get; set; }

    /// <summary>How a Slide response moves the object.</summary>
    [Export] public SlidePhysicsStrategy? SlideStrategy { get; set; }

    /// <summary>The stat multiplied after the first bounce, so the object arcs more. Empty leaves gravity alone.</summary>
    [ExportGroup("Post-Bounce Modifiers")]
    [Export] public Attr? GravityScaleAttribute { get; set; }
    /// <summary>What gravity is multiplied by after the first bounce. Above 1 falls faster, below 1 floats.</summary>
    [Export(PropertyHint.Range, "0.1,5,0.1")] public float PostBounceGravityMultiplier { get; set; } = 1f;
    /// <summary>The speed stat that each bounce cuts by the response's Velocity Retention, so the movement cannot speed back up. Empty leaves it alone.</summary>
    [Export] public Attr? BounceSpeedAttribute { get; set; }

    /// <summary>Things on these layers are ignored entirely: no response and no damage to this object.</summary>
    [ExportGroup("Layer Filtering")]
    [Export(PropertyHint.Layers3DPhysics)]
    public uint ExemptLayers { get; set; } = 0;
}
