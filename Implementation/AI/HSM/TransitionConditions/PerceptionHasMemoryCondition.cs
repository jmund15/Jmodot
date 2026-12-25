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
public partial class PerceptionHasMemoryCondition : AICondition, IAgentConfigurationWarnings
{
    /// <summary>The kind of thing looked for in the creature's memory, such as a threat.</summary>
    [Export, RequiredExport] private Category _category = null!;

    /// <summary>Ticked: passes while the creature remembers at least one. Unticked: passes while it remembers none.</summary>
    [Export] public bool Value { get; private set; } = true;

    public override string RowText => $"{(Value ? "Remembers" : "Remembers no")} {RowWords.Slot(_category)}";

    public override bool Check(Node agent, IBlackboard bb)
    {
        return bb.TryGet<AIPerceptionManager3D>(BBDataSig.PerceptionComp, out var perception) && perception != null
            && perception.GetSensedByCategory(_category).Any() == Value;
    }

    public string[] GetAgentWarnings(Node agent)
        => ConfigWarnings.RequireEntitySibling<AIPerceptionManager3D>(agent, "Memory needs an AIPerceptionManager3D on this entity.") is { } warning
            ? new[] { warning }
            : System.Array.Empty<string>();

    #region Test Helpers
#if TOOLS
    internal void SetCategory(Category category) => _category = category;
    internal void SetValue(bool value) => Value = value;
#endif
    #endregion
}
