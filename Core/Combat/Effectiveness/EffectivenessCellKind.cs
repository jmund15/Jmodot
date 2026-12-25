namespace Jmodot.Core.Combat.Effectiveness;

/// <summary>
/// The semantic of an <see cref="EffectivenessEntry"/> cell. A closed two-member set.
/// <c>Scaling</c> multiplies the hit's incoming damage by <see cref="EffectivenessEntry.Multiplier"/>.
/// <c>Immunity</c> is a designer-explicit absolute statement: the hit's damage is suppressed entirely
/// (an absolute immunity, independent of any graded <c>Multiplier</c>).
/// </summary>
public enum EffectivenessCellKind
{
    Scaling,
    Immunity,
}
