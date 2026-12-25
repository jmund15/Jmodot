namespace Jmodot.Implementation.Combat.Effects;

using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.EffectDefinitions;
using Jmodot.Core.Combat.Reactions;
using Jmodot.Core.Visual.Effects;
using Jmodot.Implementation.Shared;

/// <summary>
/// Combat effect that produces a <see cref="KnockbackResult"/> implementing
/// <see cref="IForceCarrier"/>. Final force is resolved by <see cref="KnockbackForceResolver"/>
/// from <see cref="BaseForce"/>, optional spatial curves
/// (<see cref="DistanceFalloff"/>/<see cref="ConeAngleFalloff"/> + their normalizers),
/// and <see cref="VelocityScaling"/>. Direction is the normalized vector from
/// <see cref="HitContext.EpicenterPosition"/> to the target's world position,
/// optionally flattened to horizontal to avoid lofting.
/// </summary>
[GlobalClass, Tool]
public partial class KnockbackEffect : Resource, ICombatEffect
{
    /// <summary>Strength of the push before falloff. Must be a fixed number here; any other kind gives no push. Empty gives no push.</summary>
    [ExportGroup("Force")]
    [Export] public BaseFloatValueDefinition? BaseForce { get; set; }
    /// <summary>How much a fast impact adds: the push grows by this value times 10% for each m/s of impact speed. 0 ignores speed.</summary>
    [Export] public float VelocityScaling { get; set; } = 0f;
    /// <summary>On: pushes along the ground only. Off: a target above or below the blast is also pushed up or down.</summary>
    [Export] public bool FlattenToHorizontal { get; set; } = true;

    /// <summary>Push multiplier by distance: the left end is the center of the blast, the right end is Max Range. Empty is full strength everywhere.</summary>
    [ExportGroup("Spatial Falloff")]
    [Export] public Curve? DistanceFalloff { get; set; }
    /// <summary>Push multiplier by angle from the way the attack faces: the left end is dead ahead, the right end is Max Angle Degrees. Empty ignores angle.</summary>
    [Export] public Curve? ConeAngleFalloff { get; set; }
    /// <summary>The distance, in meters, at the right end of Distance Falloff.</summary>
    [Export] public float MaxRange { get; set; } = 5.0f;
    /// <summary>The angle, in degrees, at the right end of Cone Angle Falloff.</summary>
    [Export] public float MaxAngleDegrees { get; set; } = 45.0f;

    /// <summary>
    /// Vertical bias applied to the post-flatten radial direction. 0 (default) leaves direction
    /// unchanged — pure horizontal radial impulse, identical to pre-feature behavior. Greater
    /// than 0 rotates the direction toward Vector3.Up by the given angle, so producers like a
    /// rising rock pillar can pop targets UP+OUT instead of just OUT. At 90° the impulse is
    /// pure-vertical. The rotation runs BEFORE the zero-direction guard, so a centered target
    /// (target == epicenter) becomes pure-up rather than no-impulse — the degenerate case
    /// resolves naturally without a special branch.
    /// When this is &gt; 0 the produced KnockbackResult stamps PreserveVertical=true so receivers
    /// (KnockbackComponent3D) know the Direction.Y is intentional and skip their safety-net flatten.
    /// </summary>
    [Export(PropertyHint.Range, "0,90,1")]
    public float UpwardAngleDegrees { get; set; }

    /// <summary>What kind of push this is. Reactions and immunities read them.</summary>
    [ExportGroup("Tags")]
    [Export] public Array<CombatTag> Tags { get; private set; } = new();
    IEnumerable<CombatTag> ICombatEffect.Tags => Tags;

    /// <summary>A visual effect played on the target that is pushed. Empty plays none.</summary>
    [ExportGroup("Visual")]
    [Export] public VisualEffect? Visual { get; private set; }

    public CombatResult? Apply(ICombatant target, HitContext context, float incomingMagnitudeScale = 1.0f)
    {
        var force = ResolveForce(context);
        if (force <= 0f)
        {
            return null;
        }

        if (target.OwnerNode is not Node3D targetNode)
        {
            return null;
        }

        var direction = (targetNode.GlobalPosition - context.EpicenterPosition).Normalized();
        if (FlattenToHorizontal)
        {
            direction = new Vector3(direction.X, 0f, direction.Z).Normalized();
        }

        // Upward-angle rotation runs BEFORE the zero-guard so a centered target
        // (direction == Zero) becomes pure-up: Zero*cos + Up*sin = (0, sin, 0) → Vector3.Up
        // after normalize. The degenerate case resolves naturally as a feature.
        if (UpwardAngleDegrees > 0f)
        {
            var rad = Mathf.DegToRad(UpwardAngleDegrees);
            direction = (direction * Mathf.Cos(rad) + Vector3.Up * Mathf.Sin(rad)).Normalized();
        }

        // Degenerate: epicenter == target with no upward bias, or purely vertical
        // displacement + FlattenToHorizontal=true with no upward bias.
        if (direction == Vector3.Zero)
        {
            return null;
        }

        return new KnockbackResult
        {
            Source = context.Source,
            Target = target.OwnerNode,
            Tags = Tags,
            Direction = direction,
            Force = force,
            TriggeredLaunch = false,
            PreserveVertical = UpwardAngleDegrees > 0f,
        };
    }

    private float ResolveForce(HitContext context)
    {
        if (BaseForce is null)
        {
            return 0f;
        }

        // Q2 deferred — IStatProvider not wired; only ConstantFloatDefinition is null-safe.
        if (BaseForce is not ConstantFloatDefinition)
        {
            JmoLogger.Error(this,
                $"{nameof(KnockbackEffect)}: BaseForce must be ConstantFloatDefinition until Q2 " +
                "IStatProvider plumbing is wired — ignoring.");
            return 0f;
        }

        var baseValue = BaseForce.ResolveFloatValue(null);
        return KnockbackForceResolver.Resolve(
            baseValue,
            DistanceFalloff, MaxRange,
            ConeAngleFalloff, MaxAngleDegrees,
            context,
            VelocityScaling);
    }
}
