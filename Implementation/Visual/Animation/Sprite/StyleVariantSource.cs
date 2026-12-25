namespace Jmodot.Implementation.Visual.Animation.Sprite;

using Godot;
using Godot.Collections;
using Core.Visual.Animation.Sprite;

/// <summary>
/// A resource that provides a simple string-based variant for animation,
/// ideal for representing equipment styles (e.g., "sword", "bow") or character states.
/// </summary>
[GlobalClass, Tool]
public partial class StyleVariantSource : AnimVariantSource
{
    /// <summary>The style names that may be chosen. The first one is the starting style.</summary>
    [Export] private Array<string> _styleOptions = new();

    private string? _chosen;

    /// <summary>
    /// Changes the active style. A name that is not one of the options is ignored.
    /// </summary>
    public void UpdateStyle(string styleName)
    {
        if (_styleOptions.Contains(styleName))
        {
            _chosen = styleName;
        }
    }
    // Read here, not in a constructor: the exported options are not loaded yet there.
    public override string GetAnimVariant() => _chosen ?? (_styleOptions.Count > 0 ? _styleOptions[0] : "");

    /// <inheritdoc />
    public override System.Collections.Generic.IReadOnlyList<string> PossibleVariants(StringName baseName)
        => System.Linq.Enumerable.ToArray(_styleOptions);
}
