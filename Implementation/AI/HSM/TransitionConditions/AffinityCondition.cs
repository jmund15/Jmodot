namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Affinities;
using BB;
using Core.AI.Affinities;
using Core.AI.BB;
using Core.AI;
using Core.Shared.Attributes;
using Jmodot.Implementation.AI.HSM.TransitionConditions;
using Shared;

/// <summary>
///     HSM transition condition that evaluates an agent's affinity value against a threshold.
///     An agent without the affinity never passes. Example: Transition to "Flee" state when Fear > 0.7
/// </summary>
[GlobalClass, Tool]
public partial class AffinityCondition : AICondition
{
    /// <summary>
    /// The affinity to check. Drag an Affinity resource here.
    /// </summary>
    [Export, RequiredExport]
    public Affinity TargetAffinity { get; set; } = null!;

    /// <summary>
    /// The threshold value to compare against (0-1 range).
    /// </summary>
    [Export(PropertyHint.Range, "0.0, 1.0, 0.05")]
    public float Threshold { get; set; } = 0.5f;

    /// <summary>
    /// How to compare the affinity value to the threshold.
    /// </summary>
    [Export]
    public NumericalConditionType Comparison { get; set; } = NumericalConditionType.GreaterThan;

    public override string RowText
        => $"{RowWords.Slot(TargetAffinity)} affinity {Comparison.InWords()} {RowWords.Number(Threshold)}";

    public override bool Check(Node agent, IBlackboard bb)
    {
        if (this.TargetAffinity == null)
        {
            if (IsFirstReport(agent, "AffinityCondition: TargetAffinity is not set."))
            {
                JmoLogger.Warning(this, "AffinityCondition: TargetAffinity is not set.", agent);
            }
            return false;
        }

        if (!bb.TryGet<AIAffinitiesComponent>(BBDataSig.Affinities, out var affinities) || affinities == null)
        {
            if (IsFirstReport(agent, "AffinityCondition: No AIAffinitiesComponent found in blackboard."))
            {
                JmoLogger.Warning(this, "AffinityCondition: No AIAffinitiesComponent found in blackboard.", agent);
            }
            return false;
        }

        return affinities.TryGetAffinity(this.TargetAffinity, out float value)
            && this.Comparison.CalculateFloatCondition(value, this.Threshold);
    }
}
