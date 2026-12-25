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

    private string _currentVariant = "";

    public StyleVariantSource()
    {
        // Initialize with the first style if available.
        if (_styleOptions.Count > 0)
        {
            _currentVariant = _styleOptions[0];
        }
    }

    /// <summary>
    /// Called by the AnimationOrchestrator to update the active style.
    /// </summary>
    public void UpdateStyle(string styleName)
    {
        if (_styleOptions.Contains(styleName))
        {
            _currentVariant = styleName;
        }
    }
    public override string GetAnimVariant() => _currentVariant;
}
