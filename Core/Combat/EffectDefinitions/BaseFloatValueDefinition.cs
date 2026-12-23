namespace Jmodot.Core.Combat.EffectDefinitions;

using Stats;

/// <summary>
/// Abstract base class for all float value definitions.
/// Provides a common interface for resolving float values, optionally using stats.
/// </summary>
[GlobalClass, Tool]
public abstract partial class BaseFloatValueDefinition : Resource
{
    /// <summary>
    /// Resolves the final float value, optionally using the provided stat provider.
    /// </summary>
    public abstract float ResolveFloatValue(IStatProvider? stats);

    /// <summary>
    /// Resolves an authored non-negative knob against <paramref name="stats"/>.
    /// <paramref name="value"/> is always assigned: the resolved value with <c>0</c> as its floor, so
    /// modifiers that reduce a stat past zero stop there, or <paramref name="fallback"/> when the slot is
    /// empty or the resolution is not finite. Returns <see langword="false"/> only for a non-finite
    /// resolution, so each caller logs it once in its own words. Never throws: every caller runs on
    /// the physics path.
    /// </summary>
    public static bool TryResolveNonNegative(
        BaseFloatValueDefinition? definition, IStatProvider? stats, float fallback, out float value)
    {
        if (definition == null)
        {
            value = fallback;
            return true;
        }

        float resolved = definition.ResolveFloatValue(stats);
        if (!float.IsFinite(resolved))
        {
            value = fallback;
            return false;
        }

        value = Mathf.Max(resolved, 0f);
        return true;
    }
}
