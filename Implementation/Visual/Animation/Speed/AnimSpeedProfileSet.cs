namespace Jmodot.Implementation.Visual.Animation.Speed;

using Godot;
using GCol = Godot.Collections;

/// <summary>
/// Anim-name-keyed lookup table of <see cref="AnimSpeedProfile"/>s. Lets a state
/// resolve the right speed profile for whichever locomotion animation is playing
/// (each profile's baseline is the velocity at which that anim plays at 1x),
/// instead of hardwiring a single profile per state.
/// </summary>
[Tool]
[GlobalClass]
public partial class AnimSpeedProfileSet : Resource
{
    /// <summary>
    /// One row per clip name that has a profile of its own. The first row that names the clip wins; a row
    /// with no name or no profile is passed over.
    /// </summary>
    [Export]
    private GCol.Array<AnimSpeedProfileSetEntry> _entries = new();

    /// <summary>Profile used when no entry matches the requested animation.</summary>
    [Export]
    private AnimSpeedProfile? _fallback;

    /// <summary>
    /// Returns the profile mapped to <paramref name="animName"/>, the fallback when
    /// no entry matches (or the name is null/empty), or null when neither exists.
    /// </summary>
    public AnimSpeedProfile? Resolve(StringName? animName)
    {
        if (animName == null || animName.IsEmpty)
        {
            return _fallback;
        }

        foreach (var entry in _entries)
        {
            if (entry == null || entry.Profile == null || entry.Anim == null || entry.Anim.IsEmpty)
            {
                continue;
            }
            if (entry.Anim == animName)
            {
                return entry.Profile;
            }
        }

        return _fallback;
    }

    #region Test Helpers
#if TOOLS

    internal void SetTestValues(GCol.Array<AnimSpeedProfileSetEntry> entries, AnimSpeedProfile? fallback)
    {
        _entries = entries;
        _fallback = fallback;
    }

#endif
    #endregion
}
