namespace Jmodot.Examples.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Godot;
using Implementation.AI.BB;
using Implementation.AI.HSM;
using Implementation.Combat;
using Jmodot.Core.AI.BB;
using Jmodot.Core.AI.HSM;
using Jmodot.Core.Shared;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// True while any status listed in <see cref="Statuses"/> is on the body. It starts a
/// <see cref="BehaviorSuppressedState"/>, which reads the same set to end itself, so a new status is one row in it.
/// </summary>
[GlobalClass, Tool]
public partial class StatusActiveAnyTagCondition : TransitionCondition, IResourceConfigurationWarnings
{
    /// <summary>The shared list of statuses that take over a creature's behavior. Any one of them on the body counts.</summary>
    [Export, RequiredExport] public SuppressionProfileSet Statuses { get; set; } = null!;

    public override string RowText
        => $"{(Inverted ? "None" : "Any")} active of {RowWords.List(Tags, "or", "nothing")}";

    public override bool Check(Node agent, IBlackboard bb)
        => Statuses != null
           && bb.TryGet<StatusEffectComponent>(BBDataSig.StatusEffects, out var statuses) && statuses != null
           && Statuses.IsAnyActive(statuses);

    public string[] GetResourceConfigurationWarnings()
        => Statuses == null ? ["Statuses is empty, so this check is never true. Assign the project's suppression profile set."] : [];
}
