namespace Jmodot.Core.Visual.Sprite;

using Godot;

/// <summary>
/// The rotation channel of a <see cref="FacingProfile3D"/>: how art that ROTATES to face travel is
/// oriented. Orthogonal to the mirror channel — an entity may participate in either, both, or neither.
/// </summary>
/// <remarks>
/// Configuration only — the facing angle itself is <c>JmoMath.IsoPlaneFacingAngle</c>, and one instance
/// may be shared by reference across many consumers, so nothing here is per-consumer state.
/// </remarks>
[GlobalClass, Tool]
public partial class RotationFacingConfig : Resource
{
    /// <summary>The offset of art that no rotation channel describes.</summary>
    public const float DefaultArtBaseAngleOffsetDegrees = 0f;

    /// <summary>
    /// Degrees added to the computed facing angle so the art's nose lands on the travel direction: the
    /// negative of the nose's counter-clockwise angle from screen-right, so art drawn nose-up authors -90
    /// here and nose-left art 180.
    /// </summary>
    [Export(PropertyHint.Range, "-180,180,1,degrees")] public float ArtBaseAngleOffsetDegrees { get; private set; } = DefaultArtBaseAngleOffsetDegrees;

    #region Test Helpers
#if TOOLS
    internal void SetForTest(float artBaseAngleOffsetDegrees)
    {
        this.ArtBaseAngleOffsetDegrees = artBaseAngleOffsetDegrees;
    }
#endif
    #endregion
}
