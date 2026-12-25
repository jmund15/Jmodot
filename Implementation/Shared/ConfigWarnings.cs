namespace Jmodot.Implementation.Shared;

using Core.AI.Perception;
using System.Collections.Generic;
using Core.AI.BB;
using Core.Movement.Quirks;
using Core.Shared;
using GodotExceptions;
using GColl = Godot.Collections;

/// <summary>
/// Editor-time dependency checks shared by every component that hard-fails on a missing
/// entity-scoped sibling. Centralised so the search topology matches what the entity
/// initializer actually does.
/// </summary>
public static class ConfigWarnings
{
    // Set while a run-time check reads a slot's faults. An advisory is for the Inspector and never stops a run.
    [System.ThreadStatic] private static bool s_runTimeCheck;

    /// <summary>
    /// <see cref="RequireEntitySibling{T}"/> for a lack the run survives: the Inspector reports it, and
    /// <see cref="RequireSlot{T}"/> does not throw for it.
    /// </summary>
    public static string? AdviseEntitySibling<T>(Node self, string warning) where T : Node
        => s_runTimeCheck ? null : RequireEntitySibling<T>(self, warning);

    /// <summary>
    /// One dock warning per unassigned <see cref="Core.Shared.Attributes.RequiredExportAttribute"/>
    /// member of <paramref name="obj"/>, naming its Inspector name and, when authored, the attribute's
    /// consequence. Empty when every required member is set. Append it from
    /// <c>_GetConfigurationWarnings</c>; it reports the members <c>ValidateRequiredExports</c> throws
    /// for at runtime.
    /// </summary>
    public static string[] RequiredExports(GodotObject obj)
    {
        var warnings = new List<string>();
        foreach (var member in RequiredExportMembers.For(obj.GetType()))
        {
            if (member.GetValue(obj) != null) { continue; }

            var warning = $"Required export '{member.Name.Capitalize()}' is unassigned.";
            warnings.Add(member.Consequence == null ? warning : $"{warning} {member.Consequence}");
        }
        return warnings.ToArray();
    }

    /// <summary>
    /// Returns <paramref name="warning"/> when no node of type <typeparamref name="T"/> lives
    /// under the entity that owns <paramref name="self"/>, otherwise null.
    /// </summary>
    /// <remarks>
    /// The entity initializer resolves components through a full descendant walk from the entity
    /// root, so a bare <c>GetParent()</c> check false-warns on any component nested a level
    /// deeper than the root. This climbs ancestors — scanning each one's descendants — and stops
    /// at the first ancestor owning a blackboard child, which is the entity root the initializer
    /// runs over.
    /// </remarks>
    public static string? RequireEntitySibling<T>(Node self, string warning) where T : Node
    {
        return TryFindEntitySibling<T>(self, out _) ? null : warning;
    }

    /// <summary>
    /// The warning for a goal, check or attack that reads the main target while nothing on the entity of
    /// <paramref name="self"/> publishes one. Empty when an <see cref="IPrimaryTargetPublisher"/> is there.
    /// An advisory: <see cref="RequireSlot{T}"/> does not throw for it, because the reader runs and finds no
    /// target, and a host may write the memory by other means.
    /// </summary>
    public static string[] PrimaryTargetPublisher(Node self)
    {
        if (s_runTimeCheck) { return System.Array.Empty<string>(); }

        for (var ancestor = self.GetParent(); ancestor != null; ancestor = ancestor.GetParent())
        {
            if (ancestor.TryGetFirstChildOfInterface<IPrimaryTargetPublisher>(out _, includeSubChildren: true))
            {
                return System.Array.Empty<string>();
            }

            if (ancestor.TryGetFirstChildOfInterface<IBlackboard>(out _, includeSubChildren: false)) { break; }
        }

        return new[] { "Reads the main target, but nothing on this entity publishes one. Add a target tracker." };
    }

    /// <summary>
    /// Finds the first node of type <typeparamref name="T"/> under the entity that owns
    /// <paramref name="self"/>, using the same ancestor walk
    /// <see cref="RequireEntitySibling{T}"/> performs. Editor-time only, and first-match: on an
    /// entity carrying two candidates the runtime's blackboard-resolved instance and this one can
    /// differ, which is already a scene-authoring defect the entity initializer warns about.
    /// </summary>
    public static bool TryFindEntitySibling<T>(Node self, out T? found) where T : Node
    {
        for (var ancestor = self.GetParent(); ancestor != null; ancestor = ancestor.GetParent())
        {
            if (ancestor.TryGetFirstChildOfType<T>(out found, includeSubChildren: true))
            {
                return true;
            }

            if (ancestor.TryGetFirstChildOfInterface<IBlackboard>(out _, includeSubChildren: false))
            {
                break;
            }
        }

        found = null;
        return false;
    }

    /// <summary>
    /// Renders the configuration faults of an authored movement-quirk slot list in the
    /// <see cref="ResourceSlotWarnings{T}(string, IList{T})"/> format, labelled "Movement Quirks".
    /// </summary>
    public static string[] QuirkSlotWarnings(GColl.Array<MovementQuirk3D>? quirks)
        => ResourceSlotWarnings("Movement Quirks", quirks);

    /// <summary>
    /// Renders the configuration faults of one single-slot Resource export through the same
    /// <c>'{label} '{name}' ({type}): {fault}'</c> format as the list form, without an index.
    /// <paramref name="required"/> states whether an empty slot is a fault: a required slot reads
    /// <c>'{label}: empty slot — nothing is assigned here.'</c>, an optional one is a supported mode
    /// and stays silent.
    /// </summary>
    public static string[] ResourceSlotWarnings<T>(string slotLabel, T? slot, bool required)
        where T : Resource
    {
        if (slot == null)
        {
            return required
                ? new[] { $"{slotLabel}: empty slot — nothing is assigned here." }
                : System.Array.Empty<string>();
        }
        if (slot is not IResourceConfigurationWarnings source) { return System.Array.Empty<string>(); }
        return RenderSlotWarnings(slotLabel, slot, source.GetResourceConfigurationWarnings());
    }

    /// <summary>
    /// Renders agent-dependency faults (see <see cref="RequireEntitySibling{T}"/>) under the slot
    /// that holds <paramref name="slot"/>, so the Inspector keeps the whole slot path and no host
    /// authors the condition's own wording. A null slot or no faults adds nothing.
    /// </summary>
    public static string[] ResourceSlotWarnings<T>(string slotLabel, T? slot, string[]? faults)
        where T : Resource
    {
        if (slot == null || faults == null || faults.Length == 0) { return System.Array.Empty<string>(); }
        return RenderSlotWarnings(slotLabel, slot, faults);
    }

    /// <summary>
    /// Renders the entity-dependent faults of one single-slot Resource export in the single-slot
    /// format. Only a slot implementing <see cref="IAgentConfigurationWarnings"/> contributes; a null
    /// slot adds nothing.
    /// </summary>
    public static string[] AgentSlotWarnings<T>(string slotLabel, T? slot, Node agent) where T : Resource
        => slot is IAgentConfigurationWarnings source
            ? ResourceSlotWarnings(slotLabel, slot, source.GetAgentWarnings(agent))
            : System.Array.Empty<string>();

    /// <summary>
    /// Every fault of one single-slot Resource export: the empty-slot fault when
    /// <paramref name="required"/>, then the slot's own configuration faults, then its faults against
    /// <paramref name="agent"/>. The one Inspector check for a host that holds a target or goal slot.
    /// </summary>
    public static string[] SlotWarnings<T>(string slotLabel, T? slot, Node agent, bool required) where T : Resource
    {
        var own = ResourceSlotWarnings(slotLabel, slot, required);
        var agentFaults = AgentSlotWarnings(slotLabel, slot, agent);
        if (agentFaults.Length == 0) { return own; }

        var warnings = new string[own.Length + agentFaults.Length];
        own.CopyTo(warnings, 0);
        agentFaults.CopyTo(warnings, own.Length);
        return warnings;
    }

    /// <summary>Throws when the optional slot holds a resource that reports a fault; an empty slot passes.</summary>
    public static void RequireValidSlot<T>(string slotLabel, T? slot, Node host) where T : Resource
    {
        var faults = ResourceSlotWarnings(slotLabel, slot, required: false);
        if (faults.Length > 0) { throw new NodeConfigurationException(faults[0], host); }
    }

    /// <summary>
    /// The init-time form of <see cref="SlotWarnings{T}"/> for a required slot: throws the first
    /// rendered fault, so the throw and the Inspector never disagree.
    /// </summary>
    /// <exception cref="NodeConfigurationException">The slot is empty, or faults on its own or against <paramref name="agent"/>.</exception>
    public static void RequireSlot<T>(string slotLabel, T? slot, Node agent, Node host) where T : Resource
    {
        string[] faults;
        s_runTimeCheck = true;
        try { faults = SlotWarnings(slotLabel, slot, agent, required: true); }
        finally { s_runTimeCheck = false; }
        if (faults.Length > 0) { throw new NodeConfigurationException(faults[0], host); }
    }

    /// <summary>
    /// Renders the entity-dependent faults of an authored Resource slot list in the list form of
    /// <see cref="ResourceSlotWarnings{T}(string, IList{T})"/>, one line per fault. Only slots
    /// implementing <see cref="IAgentConfigurationWarnings"/> contribute, so a host asks the capability
    /// and never a concrete type. A null slot is already reported by the list form.
    /// </summary>
    public static string[] AgentSlotWarnings<T>(string slotLabel, IList<T>? slots, Node agent) where T : Resource
    {
        if (slots == null || slots.Count == 0) { return System.Array.Empty<string>(); }

        var warnings = new List<string>();
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not IAgentConfigurationWarnings source) { continue; }

            var slot = slots[i];
            var type = slot.GetType().Name;
            var name = string.IsNullOrEmpty(slot.ResourceName) ? type : slot.ResourceName;
            foreach (var warning in source.GetAgentWarnings(agent))
            {
                warnings.Add($"{slotLabel} slot {i} '{name}' ({type}): {warning}");
            }
        }
        return warnings.ToArray();
    }

    private static string[] RenderSlotWarnings<T>(string slotLabel, T slot, string[] faults)
        where T : Resource
    {
        if (faults.Length == 0) { return System.Array.Empty<string>(); }

        var type = slot.GetType().Name;
        var name = string.IsNullOrEmpty(slot.ResourceName) ? type : slot.ResourceName;
        var warnings = new string[faults.Length];
        for (var i = 0; i < faults.Length; i++)
        {
            warnings[i] = $"{slotLabel} '{name}' ({type}): {faults[i]}";
        }
        return warnings;
    }

    /// <summary>
    /// Renders the configuration faults of an authored Resource slot list: one line per fault,
    /// each prefixed with <paramref name="slotLabel"/>, the slot index and the resource's name and
    /// type, so the Inspector shows one bullet per fault instead of a joined blob. A null slot is
    /// its own warning naming the index and no resource. Only resources implementing
    /// <see cref="IResourceConfigurationWarnings"/> contribute faults. A legal empty list yields none.
    /// </summary>
    public static string[] ResourceSlotWarnings<T>(string slotLabel, IList<T>? slots) where T : Resource
    {
        if (slots == null || slots.Count == 0) { return System.Array.Empty<string>(); }

        var warnings = new List<string>();
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (slot == null)
            {
                warnings.Add($"{slotLabel} slot {i}: empty slot — nothing is assigned here.");
                continue;
            }

            if (slot is not IResourceConfigurationWarnings source) { continue; }

            var type = slot.GetType().Name;
            var name = string.IsNullOrEmpty(slot.ResourceName) ? type : slot.ResourceName;
            foreach (var warning in source.GetResourceConfigurationWarnings())
            {
                warnings.Add($"{slotLabel} slot {i} '{name}' ({type}): {warning}");
            }
        }
        return warnings.ToArray();
    }
}
