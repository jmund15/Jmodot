namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using System.Linq;
using Core.AI.BB;
using Core.AI;
using Core.Identification;
using Core.Shared.Attributes;
using Implementation.AI.BB;
using Perception;
using Shared;

/// <summary>
/// AICondition that checks whether the AIPerceptionManager3D has active
/// memories for a given Category. Replaces BB bool flags (e.g., Critter_Threatened)
/// for perception-driven critters.
///
/// When Value=true: returns true if any active memory exists for the category (→ "threatened")
/// When Value=false: returns true if NO active memories exist (→ "safe, return to wander")
/// </summary>
[GlobalClass, Tool]
public partial class PerceptionHasMemoryCondition : AICondition
{
    /// <summary>The kind of thing to look for in the creature's memory.</summary>
    /// <summary>On: passes while something of that kind is remembered. Off: passes while nothing is.</summary>
    [Export, RequiredExport] private Category _category = null!;
    [Export] public bool Value { get; private set; } = true;

    public override string RowText => $"{(Value ? "Remembers" : "Remembers no")} {RowWords.Slot(_category)}";

    public override bool Check(Node agent, IBlackboard bb)
    {
        if (!bb.TryGet<AIPerceptionManager3D>(BBDataSig.PerceptionComp, out var perception) || perception == null)
        {
            JmoLogger.Warning(this, $"No perception manager on the blackboard, so '{_category?.CategoryName}' cannot be sensed.", agent);
            return false;
        }

        return perception.GetSensedByCategory(_category).Any() == Value;
    }

    #region Test Helpers
#if TOOLS
    internal void SetCategory(Category category) => _category = category;
    internal void SetValue(bool value) => Value = value;
#endif
    #endregion
}
