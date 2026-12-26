namespace Jmodot.Core.Combat;

using Godot;

/// <summary>
/// Converts a <see cref="HitContext2D"/> into a <see cref="HitContext"/> so the
/// dimension-agnostic <c>ICombatant.ProcessPayload</c> surface can consume 2D hits.
/// 2D-specific vectors are zero-padded on the 3D axes; 2D-aware effects should read the
/// richer <see cref="HitContext2D"/> directly. Extracted to a plain static class (no Godot
/// base type) so the field-copy parity — including <see cref="HitContext.HitSeed"/> — is
/// pure-CLR testable without instantiating a Node.
/// </summary>
public static class HitContextAdapter
{
    /// <summary>The one map from the 2D plane to the 3D ground plane: x stays x, y becomes z, and up stays empty.</summary>
    public static Vector3 To3D(Vector2 planar) => new(planar.X, 0f, planar.Y);

    public static HitContext To3D(HitContext2D c) => new HitContext
    {
        Attacker = c.Attacker,
        Source = c.Source,
        HitDirection = To3D(c.HitDirection),
        ImpactVelocity = To3D(c.ImpactVelocity),
        ClosingSpeed = c.ClosingSpeed,
        EpicenterPosition = To3D(c.EpicenterPosition),
        DistanceFromEpicenter = c.DistanceFromEpicenter,
        Kind = c.Kind,
        HitSeed = c.HitSeed,
        Continuous = c.Continuous,
        ImpactDirection = c.ImpactDirection.HasValue
            ? To3D(c.ImpactDirection.Value)
            : null,
    };
}
