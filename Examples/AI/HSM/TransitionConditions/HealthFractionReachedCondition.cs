namespace Jmodot.Examples.AI.HSM.TransitionConditions;

using System.Linq;
using Jmodot.Core.Shared;
using Godot;
using Jmodot.Core.AI.BB;
using Jmodot.Core.AI.HSM;
using Jmodot.Core.Health;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Shared.GodotExceptions;

/// <summary>
/// Passes while the health fraction is at or below a threshold this entity has not yet answered. A threshold
/// stays unanswered until a transition carrying this condition commits, so health lost to any source, in any
/// state, is still acted on. Each threshold is answered once per entity; healing back above it does not re-arm it.
/// Use <see cref="HealthFractionCrossedCondition"/> to react only to the hit that crosses a threshold.
/// </summary>
[GlobalClass, Tool]
public partial class HealthFractionReachedCondition : TransitionCondition
{
    /// <summary>The complete set of health-fraction thresholds for this transition.</summary>
    [Export]
    public Godot.Collections.Array<float> ThresholdFractions { get; set; } = new();

    public override string RowText
        => $"Health down to {string.Join(" or ", ThresholdFractions.Select(RowWords.Percent))}";

    public override bool Check(Node agent, IBlackboard bb) => FindUnanswered(bb) != null;

    public override void OnTransitionCommitted(Node agent, IBlackboard bb)
    {
        if (FindUnanswered(bb) is float threshold) { bb.Set(AnsweredKey(), threshold); }
    }

    /// <summary>The lowest threshold that health has reached below every one already answered, if any.</summary>
    private float? FindUnanswered(IBlackboard bb)
    {
        if (!bb.TryGet(BBDataSig.HealthComponent, out IHealth? health) || health == null)
        {
            throw new ResourceConfigurationException(
                $"Required blackboard dependency '{BBDataSig.HealthComponent}' was not provided.", this);
        }

        var fraction = health.CurrentHealth / health.MaxHealth;
        if (!(health.MaxHealth > 0f) || !float.IsFinite(fraction)) { return null; }

        var answered = bb.TryGet<float>(AnsweredKey(), out var lowest) ? lowest : float.PositiveInfinity;
        float? found = null;
        // Indexed: enumerating a Godot array allocates, and this runs on every physics tick.
        for (var i = 0; i < ThresholdFractions.Count; i++)
        {
            var threshold = ThresholdFractions[i];
            if (!float.IsFinite(threshold) || !(fraction <= threshold) || !(threshold < answered)) { continue; }
            if (found == null || threshold < found) { found = threshold; }
        }

        return found;
    }

    // Per resource, on the entity's own blackboard: one Resource serves every entity that authors it.
    private StringName? _answeredKey;

    private StringName AnsweredKey() => _answeredKey ??= $"health_fraction_answered_{GetInstanceId()}";
}
