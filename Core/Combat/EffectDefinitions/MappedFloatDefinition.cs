namespace Jmodot.Core.Combat.EffectDefinitions;

using Jmodot.Core.Shared.Attributes;
using Stats;

/// <summary>
/// Passes another float definition's value through a curve. Author the curve's domain and value
/// limits: a new <see cref="Curve"/> clamps both to 0..1.
/// </summary>
[GlobalClass, Tool]
public partial class MappedFloatDefinition : BaseFloatValueDefinition
{
    /// <summary>The value fed to <see cref="Map"/>. Unset resolves to 0.</summary>
    [Export, RequiredExport] public BaseFloatValueDefinition Source { get; set; } = null!;

    /// <summary>Source value to result. Unset returns the source value unchanged.</summary>
    [Export] public Curve? Map { get; set; }

    public override float ResolveFloatValue(IStatProvider? stats)
    {
        float value = Source?.ResolveFloatValue(stats) ?? 0f;
        return Map?.Sample(value) ?? value;
    }
}
