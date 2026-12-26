namespace Jmodot.Implementation.AI.Navigation.Targets;

using System;
using System.Linq;
using Core.AI.BB;
using Core.AI.Perception;
using Core.Shared.Attributes;
using Godot;
using Implementation.AI.Perception;
using Implementation.Shared;

/// <summary>Which sensed memories a sensed target treats as eligible.</summary>
public enum TargetEligibility
{
    /// <summary>Not chosen. A sensed target with this value is a configuration fault.</summary>
    Unset = 0,

    /// <summary>Every active memory, including ones decaying after their sensor lost them.</summary>
    RememberedTargets = 1,

    /// <summary>Only memories a sensor is still reporting right now.</summary>
    VisibleNow = 2,
}

/// <summary>
/// Resolves the live memories the agent's perception holds and a subclass picks out, and hands them to a
/// policy, which decides whether the result is one member or the whole set.
/// </summary>
/// <remarks>
/// A subclass offers each memory it picks through <see cref="Offer"/>, which applies liveness and
/// <see cref="Eligibility"/>. It runs every steering tick.
/// </remarks>
[GlobalClass, Tool]
public abstract partial class SensedTarget3D : MovementTarget3D
{
    /// <summary>
    /// How the eligible members become a sample: nearest one, or the whole set. Required.
    /// </summary>
    [Export, RequiredExport] public TargetPolicy3D? Policy { get; private set; }

    /// <summary>
    /// Remembered targets include memories decaying after loss; visible-now only what a sensor
    /// still reports. Unset is a fault, never an implicit default.
    /// </summary>
    [Export] public TargetEligibility Eligibility { get; private set; } = TargetEligibility.Unset;

    /// <summary>
    /// The one validity rule, read every resolve: a required slot is empty or unset, or the policy
    /// reports itself unusable. Allocation-free; the warnings below word the same faults for the Inspector.
    /// </summary>
    protected virtual bool IsUsable
        => Eligibility != TargetEligibility.Unset && Policy != null && Policy.IsUsable;

    public override TargetSampleGeometry Geometry => Policy?.Geometry ?? TargetSampleGeometry.Member;

    /// <summary>
    /// Offers every memory this target picks. Returns what the agent lacks when the target cannot be read on it
    /// at all, which resolves Unavailable; null otherwise.
    /// </summary>
    protected abstract string? Collect(Vector3 agentPosition, IBlackboard bb, AIPerceptionManager3D memory,
        TargetSample sample);

    protected void Offer(Perception3DInfo info, Vector3 agentPosition, TargetSample sample)
    {
        if (!info.IsLiveTarget()) { return; }
        if (Eligibility == TargetEligibility.VisibleNow && !info.IsSensing) { return; }
        sample.AddMember(TargetMember.FromMemory(info, agentPosition));
    }

    public override void Resolve(Vector3 agentPosition, IBlackboard bb,
        AIPerceptionManager3D? memory, TargetSample sample)
    {
        sample.Clear();

        if (!IsUsable)
        {
            Refuse(sample);
            return;
        }

        if (memory == null)
        {
            Refuse(sample, MissingManager);
            return;
        }

        if (Collect(agentPosition, bb, memory, sample) is { } lacking)
        {
            sample.Clear();
            Refuse(sample, lacking);
            return;
        }

        if (!sample.HasMembers)
        {
            sample.State = TargetSampleState.Empty;
            return;
        }

        Policy!.Apply(sample);
    }

    // It runs every tick while the fault lasts, so the words are only built for the one line logged.
    private void Refuse(TargetSample sample, string? lacking = null)
    {
        sample.State = TargetSampleState.Unavailable;
        if (!sample.TryBeginLog(TargetLogKind.ConfigError)) { return; }

        var reason = lacking ?? ConfigWarnings.SetupFaults(this).FirstOrDefault() ?? "its policy is unusable.";
        JmoLogger.Error(this, $"{GetType().Name} '{ResourceName}' cannot resolve: {reason}");
    }

    public override string[] GetResourceConfigurationWarnings()
        => Eligibility == TargetEligibility.Unset
            ? new[]
            {
                "Eligibility is Unset. Choose RememberedTargets to include memories decaying after " +
                "loss, or VisibleNow to use only what a sensor currently reports.",
            }
            : Array.Empty<string>();

    public override string[] GetAgentWarnings(Node agent)
    {
        var warning = ConfigWarnings.RequireEntitySibling<AIPerceptionManager3D>(agent, MissingManager);
        return warning == null ? Array.Empty<string>() : new[] { warning };
    }

    private const string MissingManager =
        "Sensed targeting needs an AIPerceptionManager3D on this entity.";

    #region Test Helpers
#if TOOLS
    internal void SetPolicyForTest(TargetPolicy3D? policy) => Policy = policy;
    internal void SetEligibilityForTest(TargetEligibility eligibility) => Eligibility = eligibility;
#endif
    #endregion
}
