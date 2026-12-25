namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;

/// <summary>
/// One row of an <see cref="AnimSpeedProfileSet"/>: pairs a locomotion animation
/// name with the speed profile that plays it at 1x when the entity moves at the
/// profile's baseline velocity.
/// </summary>
[Tool]
[GlobalClass]
public partial class AnimSpeedProfileSetEntry : Resource
{
    /// <summary>Locomotion animation name this entry applies to (e.g. "walk", "run").</summary>
    [Export]
    public StringName Anim { get; private set; } = new StringName("");

    /// <summary>Profile resolved when this entry's animation is playing.</summary>
    [Export]
    public AnimSpeedProfile? Profile { get; private set; }

    #region Test Helpers
#if TOOLS

    internal void SetTestValues(StringName anim, AnimSpeedProfile? profile)
    {
        Anim = anim;
        Profile = profile;
    }

#endif
    #endregion
}
