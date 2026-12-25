namespace Jmodot.Core.Visual.Animation.Sprite;

using Godot;
using System.Collections.Generic;

/// <summary>
/// An abstract Resource that defines a strategy for combining a base animation name
/// with a set of variants (like direction, style, etc.) to produce a final, playable animation name.
/// This decouples the naming logic from the animation components entirely.
/// </summary>
[GlobalClass, Tool]
public abstract partial class AnimationNamingConvention : Resource
{
    /// <summary>
    /// Combines a base name and variants into a final animation name.
    /// </summary>
    /// <param name="baseName">The core animation name (e.g., "run", "attack").</param>
    /// <param name="variants">An ordered list of variant strings (e.g., ["N", "sword"]).</param>
    /// <returns>The final animation name to be played (e.g., "run_N_sword").</returns>
    public abstract StringName GetFullAnimationName(StringName baseName, IEnumerable<string> variants);

    /// <summary>
    /// The inverse of <see cref="GetFullAnimationName"/>: the base names <paramref name="fullName"/> could have
    /// been built on, likeliest first. The caller keeps the first one that builds it back. The default is every
    /// leading part, for a convention that puts the base name first; any other convention overrides this.
    /// </summary>
    public virtual IEnumerable<StringName> BaseNameCandidates(StringName fullName)
    {
        var name = fullName.ToString();
        for (var length = 1; length < name.Length; length++)
        {
            yield return name[..length];
        }
    }
}
