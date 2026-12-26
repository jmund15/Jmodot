using Jmodot.Core.Identification;

namespace Jmodot.Core.Combat;

/// <summary>
/// A unique identifier for gameplay concepts (e.g., "Stun", "Poison", "Fire").
/// Used to tag Status Effects and drive State Machine transitions.
/// Inherits from <see cref="Category"/> so the tag IS a category and participates
/// in hierarchical matching directly. Configure <see cref="Category.ParentCategories"/>
/// to express relationships like Burn → Fire → Elemental.
/// </summary>
[GlobalClass, Tool]
public partial class CombatTag : Category
{
    /// <summary>
    /// Priority of this tag for reaction resolution (e.g., Stun > Damage).
    /// Lower value = Higher priority.
    /// </summary>
    [Export] public int Priority { get; set; }

    /// <summary>
    /// Optional stacking policy for effects with this tag.
    /// Defines how multiple instances of the same effect stack
    /// (max instances, overflow behavior, duration handling).
    /// </summary>
    /// <remarks>
    /// If null, effects use default behavior (unlimited stacking, independent durations).
    /// </remarks>
    [Export] public StackPolicy? StackPolicy { get; set; }
}
