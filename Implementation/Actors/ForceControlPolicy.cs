namespace Jmodot.Implementation.Actors;

using Godot;
using Jmodot.Core.Combat.EffectDefinitions;
using Jmodot.Core.Stats;
using Jmodot.Implementation.Physics;

/// <summary>
/// How a body answers being held: how much it resists, how strong a hold overpowers it, and when it is free again.
/// Hold is a provider's pull over the body's <see cref="Resistance"/>. One file can serve every body, because what
/// differs between them is read from their stats.
/// </summary>
[GlobalClass, Tool]
public partial class ForceControlPolicy : Resource
{
    /// <summary>What a receiver with no policy of its own answers with: no slots filled, the default thresholds.</summary>
    public static readonly ForceControlPolicy Default = new();

    /// <summary>How heavy the body is. Twice the mass is pushed, dragged and swept half as easily. Empty counts as 1.</summary>
    [ExportGroup("Resistance")]
    [Export] public BaseFloatValueDefinition? Mass { get; set; }

    /// <summary>How big the body is. A body twice its size is held half as easily. Empty counts as 1.</summary>
    [Export] public BaseFloatValueDefinition? Size { get; set; }

    /// <summary>How firmly the body stands, whatever its weight: 0 not at all, 1 like twice its mass, 5 rooted. Empty counts as 0.</summary>
    [Export] public BaseFloatValueDefinition? Stability { get; set; }

    /// <summary>The hold that overpowers a body and takes its control. Raise it and every body is harder to sweep up.</summary>
    [ExportGroup("Hold")]
    [Export(PropertyHint.Range, "0.1,50.0,0.1")] public float LossThreshold { get; set; } = 14f;

    /// <summary>
    /// The hold under which a body is free: nothing carries it below this, and control comes back. Raise it and a
    /// weakening hold lets go sooner. It stays below the hold that overpowers; between the two a body is dragged along
    /// and still in control, unless it was already overpowered.
    /// </summary>
    [Export(PropertyHint.Range, "0.0,50.0,0.1")] public float RegainThreshold { get; set; } = 11f;

    /// <summary>Mass x size x (1 + stability): what every outside push on the body is divided by. Always above zero.</summary>
    public float Resistance(IStatProvider? stats)
        => ImpactPhysics.ClampMass(this.Mass?.ResolveFloatValue(stats) ?? 1f)
           * ImpactPhysics.ClampMass(this.Size?.ResolveFloatValue(stats) ?? 1f)
           * (1f + ImpactPhysics.ClampStability(this.Stability?.ResolveFloatValue(stats) ?? 0f));

    /// <summary>
    /// How much of a carry a hold gives a body: none up to <see cref="RegainThreshold"/>, all of it from
    /// <see cref="LossThreshold"/>, a straight line between. A body that is not <paramref name="overpowered"/> still
    /// fights and takes half: with more, one walking the way it is carried would keep pace with its carrier and never
    /// be held hard enough to be taken.
    /// </summary>
    public float CarryShare(float hold, bool overpowered)
    {
        float share = this.LossThreshold > this.RegainThreshold
            ? Mathf.Clamp((hold - this.RegainThreshold) / (this.LossThreshold - this.RegainThreshold), 0f, 1f)
            : hold >= this.LossThreshold ? 1f : 0f;
        return overpowered ? share : share * 0.5f;
    }
}
