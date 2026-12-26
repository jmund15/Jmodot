namespace Jmodot.Implementation.AI.Navigation.Targets;

using System.Linq;
using Core.AI.BB;
using Core.Identification;
using Godot;
using Implementation.AI.Perception;

/// <summary>Picks every memory in one category.</summary>
[GlobalClass, Tool]
public partial class CategoryTarget3D : SensedTarget3D
{
    /// <summary>
    /// The sensed category this target reads. Required: with no category the target resolves
    /// Unavailable and says so in the Inspector.
    /// </summary>
    [Export] public Category? Category { get; private set; }

    protected override bool IsUsable => Category != null && base.IsUsable;

    protected override string? Collect(Vector3 agentPosition, IBlackboard bb, AIPerceptionManager3D memory,
        TargetSample sample)
    {
        foreach (var info in memory.GetSensedByCategory(Category!)) { Offer(info, agentPosition, sample); }
        return null;
    }

    public override string[] GetResourceConfigurationWarnings()
        => Category == null
            ? base.GetResourceConfigurationWarnings()
                .Prepend("Category is empty. Choose the sensed category this target reads.").ToArray()
            : base.GetResourceConfigurationWarnings();

    #region Test Helpers
#if TOOLS
    internal void SetCategoryForTest(Category? category) => Category = category;
#endif
    #endregion
}
