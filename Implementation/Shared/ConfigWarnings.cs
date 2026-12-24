namespace Jmodot.Implementation.Shared;

using Core.AI.BB;
using Core.Shared;
using GodotExceptions;

/// <summary>
/// The one source of setup warnings: the fault walk over a node's exported Resources, and the checks
/// for a missing entity-scoped sibling, whose search topology matches what the entity initializer does.
/// </summary>
public static class ConfigWarnings
{
    /// <summary>
    /// Every setup fault of <paramref name="node"/>'s own exports and of every exported Resource under it, at
    /// any depth: unassigned required fields, empty list slots, numbers outside their Inspector range, and what
    /// each Resource reports through <see cref="IResourceConfigurationWarnings"/> and
    /// <see cref="IAgentConfigurationWarnings"/>. A fault on a Resource starts with the path to it
    /// (<c>Autonomy › Transitions[2] › Conditions[0]</c>); a fault on the node itself has no path. A node
    /// returns this from <c>_GetConfigurationWarnings</c>, so no node forwards its Resources' faults by hand.
    /// </summary>
    public static string[] SetupFaults(Node node) => SetupFaults(node, node.GetType());

    /// <summary>
    /// The form for a node whose script does not run in the editor: there <paramref name="node"/> is a
    /// placeholder of its engine class, and <paramref name="scriptType"/> names the type its script declares.
    /// </summary>
    public static string[] SetupFaults(Node node, System.Type scriptType)
    {
        var walk = new SetupFaultWalk(node);
        walk.VisitNode(node, scriptType);
        return walk.Faults;
    }

    /// <summary>
    /// The same faults for a Resource looked at on its own. Its own faults have no path. With no entity to
    /// check against, <see cref="IAgentConfigurationWarnings"/> faults are left out.
    /// </summary>
    public static string[] SetupFaults(Resource resource)
    {
        var walk = new SetupFaultWalk(agent: null);
        walk.VisitResource(resource, string.Empty);
        return walk.Faults;
    }

    /// <summary>
    /// The path a designer follows to one entry of a list export, as <see cref="SetupFaults(Node)"/> words
    /// it, for a node that adds a check of its own about that entry.
    /// </summary>
    public static string SlotPath(Node node, string member, int index, Resource? slot)
    {
        var path = $"{SetupFaultWalk.Join(node.Name, member.Capitalize())}[{index}]";
        return slot == null ? path : $"{path} '{SetupFaultWalk.Label(slot)}'";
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
    /// Throws the first fault <see cref="SetupFaults(Resource)"/> finds in an optional slot, so the throw and
    /// the Inspector never disagree. An empty slot passes.
    /// </summary>
    /// <exception cref="NodeConfigurationException">The slot holds a Resource with a setup fault.</exception>
    public static void RequireValidSlot(string slotLabel, Resource? slot, Node host, Node? agent = null)
    {
        if (slot != null) { ThrowFirstFault(slotLabel, slot, agent, host); }
    }

    /// <summary>
    /// The form for a slot that must be filled. It also checks the Resource against
    /// <paramref name="agent"/>, the entity it runs on.
    /// </summary>
    /// <exception cref="NodeConfigurationException">The slot is empty or holds a Resource with a setup fault.</exception>
    public static void RequireSlot(string slotLabel, Resource? slot, Node agent, Node host)
    {
        if (slot == null) { throw new NodeConfigurationException(SetupFaultWalk.EmptySlot(slotLabel), host); }
        ThrowFirstFault(slotLabel, slot, agent, host);
    }

    private static void ThrowFirstFault(string slotLabel, Resource slot, Node? agent, Node host)
    {
        var walk = new SetupFaultWalk(agent);
        walk.VisitResource(slot, slotLabel);
        if (walk.Faults is { Length: > 0 } faults) { throw new NodeConfigurationException(faults[0], host); }
    }
}
