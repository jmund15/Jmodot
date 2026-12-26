namespace Jmodot.Implementation.Combat;

using AI.BB;
using Core.Combat.Reactions;
using Godot;
using Jmodot.Core.Components;
using Jmodot.Core.Pooling;
using Jmodot.Core.AI.BB;
using Jmodot.Implementation.Combat;
using Jmodot.Core.Combat;
using Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Status;

/// <summary>
/// Listens to the Combatant and pushes results into the Blackboard's Event Log.
/// </summary>
[GlobalClass]
public partial class CombatLogger : Node, IComponent, IBlackboardProvider, IPoolResetable
{
    private CombatantComponent? _combatant;
    private readonly List<IEntityBodyGraph> _graphs = new();
    private readonly List<CombatantComponent> _bodyCombatants = new();
    private readonly List<CombatantComponent> _dyingMembers = new();

    /// <summary>
    /// Set to true to enable verbose logging of combat events to the Godot console.
    /// Toggle this during debugging/testing sessions.
    /// </summary>
    public static bool VerboseLoggingEnabled { get; set; } = false;

    private readonly CombatLog _log = new();

    /// <summary>
    /// The log is published in Phase 0 so consumers whose own Initialize reads
    /// <see cref="BBDataSig.CombatLog"/> cannot lose a scene-order race against this
    /// component's Phase-1 creation of it.
    /// </summary>
    public (StringName Key, object Value)? Provision => (BBDataSig.CombatLog, _log);

    public bool Initialize(IBlackboard bb)
    {
        Teardown();

        if (!bb.TryGet<CombatantComponent>(BBDataSig.CombatantComponent, out var c) || c == null)
        {
            JmoLogger.Debug(this, "[Combat] Required dependency BBDataSig.CombatantComponent not found");
            return false;
        }
        _combatant = c;

        IsInitialized = true;
        Initialized?.Invoke();
        return true;
    }

    public void OnPostInitialize()
    {
        if (_combatant == null) { return; }
        _combatant.CombatResultEvent += HandleCombatResultEvent;

        var entity = Owner ?? GetParent();
        if (entity == null) { return; }
        foreach (var graph in entity.GetChildrenOfInterface<IEntityBodyGraph>())
        {
            if (!graph.MemberHitsAreOwn) { continue; }
            _graphs.Add(graph);
            graph.BodyGraphChanged += RefreshBodyCombatants;
        }
        RefreshBodyCombatants();
    }

    /// <summary>
    /// Re-reads every body graph's roster so a hit on any member reaches this log once. Only
    /// <see cref="HitReport"/> is forwarded: a member's death is not the creature's death.
    /// </summary>
    private void RefreshBodyCombatants()
    {
        var wanted = new HashSet<CombatantComponent>();
        foreach (var graph in _graphs)
        {
            foreach (var node in graph.BodyGraphNodes.ToArray())
            {
                if (!GodotObject.IsInstanceValid(node)) { continue; }
                if (node.TryGetFirstChildOfType<CombatantComponent>(out var member, includeSubChildren: true)
                    && member != null && member != _combatant)
                {
                    wanted.Add(member);
                }
            }
        }

        foreach (var member in _bodyCombatants.ToArray())
        {
            if (wanted.Remove(member)) { continue; }
            _bodyCombatants.Remove(member);
            if (!GodotObject.IsInstanceValid(member)) { continue; }
            if (member.Health is { IsDead: true })
            {
                // A killing payload publishes its hit report after the death that dropped the member,
                // so the member stays subscribed until that report arrives.
                _dyingMembers.Add(member);
            }
            else { member.CombatResultEvent -= HandleBodyResultEvent; }
        }

        foreach (var member in wanted)
        {
            _bodyCombatants.Add(member);
            member.CombatResultEvent += HandleBodyResultEvent;
        }
    }

    private void HandleBodyResultEvent(CombatResult result)
    {
        if (result is not HitReport hit) { return; }
        HandleCombatResultEvent(result);
        if (hit.Killed) { ReleaseDyingMembers(); }
    }

    private void ReleaseDyingMembers()
    {
        foreach (var member in _dyingMembers)
        {
            if (GodotObject.IsInstanceValid(member)) { member.CombatResultEvent -= HandleBodyResultEvent; }
        }
        _dyingMembers.Clear();
    }

    private void HandleCombatResultEvent(CombatResult result)
    {
        _log.Log(result);

        if (VerboseLoggingEnabled)
        {
            LogVerbose(result);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsInitialized) { return; }
        _log.UpdateCombatTime((float)delta);
    }

    public void OnPoolReset()
    {
        Teardown();
        _log.Clear();
        IsInitialized = false;
    }

    // Released on deletion, never on tree exit: a move exits the tree too.
    public override void _Notification(int what)
    {
        if (what != NotificationPredelete) { return; }
        Teardown();
    }

    /// <summary>
    /// Teardown-first in <see cref="Initialize"/> is what makes a second entity-init pass safe:
    /// the driver runs Phase 2 unconditionally for every component that returned true, so without
    /// this a pool-reuse or rebind pass would log every combat result twice.
    /// </summary>
    private void Teardown()
    {
        if (_combatant != null)
        {
            _combatant.CombatResultEvent -= HandleCombatResultEvent;
        }

        foreach (var graph in _graphs) { graph.BodyGraphChanged -= RefreshBodyCombatants; }
        _graphs.Clear();
        foreach (var member in _bodyCombatants)
        {
            if (GodotObject.IsInstanceValid(member)) { member.CombatResultEvent -= HandleBodyResultEvent; }
        }
        _bodyCombatants.Clear();
        ReleaseDyingMembers();
    }

    #region Verbose Logging

    /// <summary>
    /// Outputs detailed combat event information to the Godot console for debugging.
    /// Call this manually or set VerboseLoggingEnabled = true for automatic logging.
    /// </summary>
    /// <param name="result">The combat result to log.</param>
    public void LogVerbose(CombatResult result)
    {
        if (result == null)
        {
            JmoLogger.Warning(this, "LogVerbose called with null result");
            return;
        }

        var sb = new StringBuilder();
        var frameId = Engine.GetPhysicsFrames();
        var combatTime = _log.CombatTimeElapsed;

        // Header
        sb.AppendLine("╔══════════════════════════════════════════════════════════════");
        sb.AppendLine($"║ COMBAT EVENT: {result.GetType().Name}");
        sb.AppendLine($"║ Frame: {frameId} | Combat Time: {combatTime:F3}s");
        sb.AppendLine("╠══════════════════════════════════════════════════════════════");

        // Source and Target
        var sourceName = result.Source.IfValid()?.Name ?? "(null)";
        var targetName = result.Target.IfValid()?.Name ?? "(null)";
        sb.AppendLine($"║ Source: {sourceName}");
        sb.AppendLine($"║ Target: {targetName}");

        // Tags
        if (result.Tags != null)
        {
            sb.Append("║ Tags: ");
            var tagNames = new System.Collections.Generic.List<string>();
            foreach (var tag in result.Tags)
            {
                if (tag != null)
                {
                    tagNames.Add($"{tag.CategoryName} (P:{tag.Priority})");
                }
            }
            sb.AppendLine(tagNames.Count > 0 ? string.Join(", ", tagNames) : "(none)");
        }

        // Type-specific details
        sb.AppendLine("╠──────────────────────────────────────────────────────────────");
        AppendResultDetails(sb, result);

        sb.AppendLine("╚══════════════════════════════════════════════════════════════");

        JmoLogger.Info(this, sb.ToString());
    }

    private void AppendResultDetails(StringBuilder sb, CombatResult result)
    {
        switch (result)
        {
            case DamageResult dmg:
                sb.AppendLine($"║ Original Amount: {dmg.OriginalAmount:F2}");
                sb.AppendLine($"║ Final Amount:    {dmg.FinalAmount:F2} (after armor/mitigation)");
                sb.AppendLine($"║ Is Critical:     {dmg.IsCritical}");
                sb.AppendLine($"║ Is Fatal:        {dmg.IsFatal}");
                break;

            case HitReport hit:
                sb.AppendLine($"║ Damage:          {hit.Damage:F2} | Killed: {hit.Killed} | Overkill: {hit.Overkill:F2}");
                sb.AppendLine($"║ Push (m/s):      {hit.AppliedDeltaV:F2} | Critical: {hit.IsCritical} | Kind: {hit.Kind}");
                sb.AppendLine($"║ Weight:          {hit.Weight:F2} (damage {hit.DamageFraction:F2}, push {hit.PushFraction:F2}) | Magnitude: {hit.Magnitude:F2}");
                sb.AppendLine($"║ Attacker:        {hit.Attacker.IfValid()?.Name.ToString() ?? "(null)"} | Point: {hit.Point}");
                break;

            case DeathReport death:
                sb.AppendLine($"║ Killer:          {death.Killer.IfValid()?.Name.ToString() ?? "(none)"} | Kind: {death.Kind} | Paired: {death.Paired}");
                sb.AppendLine($"║ Magnitude:       {death.Magnitude:F2} | Overkill: {death.Overkill:F2} | Point: {death.Point}");
                break;

            case KnockbackAppliedResult push:
                sb.AppendLine($"║ Applied push:    {push.DeltaV:F2} m/s toward {push.Direction}");
                break;

            case HealResult heal:
                sb.AppendLine($"║ Amount Healed:   {heal.AmountHealed:F2}");
                sb.AppendLine($"║ Overhealing:     {heal.Overhealing:F2}");
                break;

            case StatusResult status:
                var runnerType = status.Runner?.GetType().Name ?? "(null)";
                var runnerTags = status.Runner?.Tags;
                sb.AppendLine($"║ Status Runner:   {runnerType}");
                if (runnerTags != null)
                {
                    sb.Append("║ Runner Tags:     ");
                    var runnerTagNames = new System.Collections.Generic.List<string>();
                    foreach (var tag in runnerTags)
                    {
                        if (tag != null) { runnerTagNames.Add(tag.CategoryName); }
                    }
                    sb.AppendLine(string.Join(", ", runnerTagNames));
                }
                break;

            case StatusExpiredResult expired:
                sb.AppendLine($"║ Was Dispelled:   {expired.WasDispelled}");
                sb.AppendLine($"║ Ended:           {(expired.WasDispelled ? "Manually stopped" : "Completed naturally")}");
                break;

            case StatResult stat:
                sb.AppendLine("║ Stat modification applied (details TODO)");
                sb.AppendLine($"║ Attribute Affected: {stat.AttributeAffected}.");
                break;

            case EffectResult effect:
                sb.AppendLine($"║ Effect:          {effect.EffectDescription ?? "(no description)"}");
                break;

            default:
                sb.AppendLine($"║ (Unknown result type: {result.GetType().Name})");
                break;
        }
    }

    #endregion

    // ... IComponent ...
    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };
    public Node GetUnderlyingNode() => this;
}
