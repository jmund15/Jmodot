namespace Jmodot.Implementation.Shared;

using System.Collections.Generic;
using System.Linq;
using Core.AI.Perception;
using Core.Shared;
using Godot;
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
        var walk = new SetupFaultWalk(node, withAdvice: true);
        walk.VisitNode(node, scriptType);
        return walk.Faults;
    }

    /// <summary>
    /// The same faults for a Resource looked at on its own. Its own faults have no path. With no entity to
    /// check against, <see cref="IAgentConfigurationWarnings"/> faults are left out.
    /// </summary>
    public static string[] SetupFaults(Resource resource)
    {
        var walk = new SetupFaultWalk(agent: null, withAdvice: true);
        walk.VisitResource(resource, string.Empty);
        return walk.Faults;
    }

    /// <summary>
    /// The sentence for a slot or field that must be filled and is not, worded by its Inspector label. Every
    /// warning and every throw about one uses it.
    /// </summary>
    public static string EmptyRequired(string memberName) => $"'{memberName.Capitalize()}' is empty. It must be filled.";

    /// <summary>The warning for an animation library that lacks a clip something plays; the default library has no name.</summary>
    public static string MissingClip(Godot.StringName library, Godot.StringName clip)
        => $"{(library.IsEmpty ? "The default animation library" : $"Animation library '{library}'")} has no '{clip}' clip.";

    /// <summary>
    /// The path a designer follows to one entry of a list export, as <see cref="SetupFaults(Node)"/> words
    /// it, for a node that adds a check of its own about that entry.
    /// </summary>
    public static string SlotPath(Node node, string member, int index, Resource? slot)
    {
        var path = $"{SetupFaultWalk.Join(node.Name, member.Capitalize())}[{index}]";
        return slot == null ? path : $"{path} '{slot.RowLabel()}'";
    }

    /// <summary>
    /// Returns <paramref name="warning"/> when no node of type <typeparamref name="T"/> lives
    /// under the entity that owns <paramref name="self"/>, otherwise null.
    /// </summary>
    /// <remarks>
    /// The entity initializer resolves components through a full descendant walk from the entity
    /// root, so a bare <c>GetParent()</c> check false-warns on any component nested a level
    /// deeper than the root. This climbs from <paramref name="self"/>, scanning each node's descendants, and
    /// stops at the first one owning a blackboard child, which is the entity root the initializer runs over.
    /// So <paramref name="self"/> may be that root or any node under it.
    /// </remarks>
    public static string? RequireEntitySibling<T>(Node self, string warning) where T : class
    {
        return IsPartOpenedAlone(self) || HasEntitySibling<T>(self) ? null : warning;
    }

    /// <summary>
    /// Whether <paramref name="node"/> runs the script <typeparamref name="T"/> or one that inherits it. It answers in
    /// the editor too, where a script that is not <c>[Tool]</c> is only a placeholder and <c>node is T</c> is false.
    /// </summary>
    public static bool RunsScript<T>(Node node) where T : Node => IsA<T>(node);

    // A script that is not [Tool] is only a placeholder in the editor, where `is` answers no, so this asks its script.
    private static bool IsA<T>(Node node) where T : class
        => node is T
           || (node.GetScript().As<Script>() is { } script
               && ScriptTypes.TryGetValue(script.ResourcePath, out var type) && typeof(T).IsAssignableFrom(type));

    private static bool HasEntitySibling<T>(Node self) where T : class
        => EntityLookup.EntityScopes(self).Any(scope => scope.GetChildrenOfType<Node>().Any(IsA<T>));

    private static Dictionary<string, System.Type>? _scriptTypes;

    private static Dictionary<string, System.Type> ScriptTypes
        => _scriptTypes ??= typeof(ConfigWarnings).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes(typeof(ScriptPathAttribute), false)
                .Select(attribute => (((ScriptPathAttribute)attribute).Path, Type: type)))
            .DistinctBy(entry => entry.Path)
            .ToDictionary(entry => entry.Path, entry => entry.Type);

    /// <summary>
    /// Whether the editor has a part of an entity open, such as a state saved as its own scene. What the rest
    /// of the entity holds is not there to check, so it is checked where the part is used.
    /// </summary>
    public static bool IsPartOpenedAlone(Node self)
        => self.IsInsideTree() && self.GetTree().EditedSceneRoot is { } edited
           && (edited == self || edited.IsAncestorOf(self))
           && EntityLookup.FindRoot(self) == null;

    /// <summary>
    /// The warning for a goal, check or attack that reads the main target while nothing on the entity of
    /// <paramref name="self"/> publishes one. Empty when an <see cref="IPrimaryTargetPublisher"/> is there.
    /// A Resource gives it as <see cref="IAgentConfigurationWarnings.GetAgentAdvice"/>, because the reader runs
    /// and finds no target, and a host may write the memory by other means.
    /// </summary>
    public static string[] PrimaryTargetPublisher(Node self)
    {
        if (IsPartOpenedAlone(self)
            || HasEntitySibling<IPrimaryTargetPublisher>(self))
        {
            return System.Array.Empty<string>();
        }

        return new[] { "Reads the main target, but nothing on this entity publishes one. Add a target tracker." };
    }

    /// <summary>
    /// Finds the first node of type <typeparamref name="T"/> under the entity that owns
    /// <paramref name="self"/>, using the same ancestor walk
    /// <see cref="RequireEntitySibling{T}"/> performs. Editor-time only, and first-match: on an
    /// entity carrying two candidates the runtime's blackboard-resolved instance and this one can
    /// differ, which is already a scene-authoring defect the entity initializer warns about. It returns an instance,
    /// so in the editor it does not find a script that is not <c>[Tool]</c>; for a yes or no use
    /// <see cref="RequireEntitySibling{T}"/>.
    /// </summary>
    public static bool TryFindEntitySibling<T>(Node self, out T? found) where T : class
    {
        foreach (var scope in EntityLookup.EntityScopes(self))
        {
            if (scope.TryGetFirstChildOfInterface<T>(out found, includeSubChildren: true)) { return true; }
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
        if (slot == null) { throw new NodeConfigurationException(EmptyRequired(slotLabel), host); }
        ThrowFirstFault(slotLabel, slot, agent, host);
    }

    private static void ThrowFirstFault(string slotLabel, Resource slot, Node? agent, Node host)
    {
        var walk = new SetupFaultWalk(agent, withAdvice: false);
        walk.VisitResource(slot, slotLabel);
        if (walk.Faults is { Length: > 0 } faults) { throw new NodeConfigurationException(faults[0], host); }
    }
}
