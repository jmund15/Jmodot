namespace Jmodot.Implementation.Shared;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Core.Shared;
using GColl = Godot.Collections;

/// <summary>
/// One pass over the exported Resources reachable from a node or a Resource, collecting every setup fault
/// under the path a designer follows to reach it. A Resource is visited once, at the first path that
/// reaches it, so a loop ends and a shared Resource reports its fault once.
/// </summary>
/// <remarks>
/// It reads exported members and calls the two warning interfaces, whose contract is editor-safe. It calls
/// nothing else on a Resource, because the rest may need a running game.
/// </remarks>
internal sealed class SetupFaultWalk
{
    private readonly record struct Child(object? Value, Type Declared, string Path);

    private readonly Node? _agent;
    private readonly bool _withAdvice;
    private readonly HashSet<Resource> _visited = new(ReferenceEqualityComparer.Instance);
    private readonly List<string> _faults = new();

    /// <param name="agent">The node entity-dependent faults are checked against, or null to leave them out.</param>
    /// <param name="withAdvice">True for the Inspector. A check that throws leaves out what a run survives.</param>
    internal SetupFaultWalk(Node? agent, bool withAdvice)
    {
        _agent = agent;
        _withAdvice = withAdvice;
    }

    internal string[] Faults => _faults.ToArray();

    /// <summary>
    /// Visits the exports of <paramref name="node"/>, whose own faults carry no path. When the editor holds
    /// the node as a placeholder (its script does not run there), <paramref name="scriptType"/> is the type
    /// that script declares, and the values are read by name.
    /// </summary>
    internal void VisitNode(Node node, Type scriptType)
    {
#if TOOLS
        NodeVisited(node);
#endif
        foreach (var child in VisitMembers(node, scriptType, string.Empty, node.Name)) { VisitValue(child); }
    }

    /// <summary>Visits one Resource. <paramref name="path"/> prefixes each fault; it is empty when the Resource is the root.</summary>
    internal void VisitResource(Resource resource, string path)
    {
        if (!_visited.Add(resource) || resource.GetType().Assembly == typeof(Resource).Assembly) { return; }

        var prefix = path.Length == 0 ? string.Empty : $"{path} '{resource.RowLabel()}': ";
        var faultsBefore = _faults.Count;
        var children = VisitMembers(resource, resource.GetType(), prefix, path);
        AddReported(resource, prefix, fieldFaultFound: _faults.Count > faultsBefore);
        foreach (var child in children) { VisitValue(child); }
    }

    private static string EmptySlot(string path) => $"{path}: empty slot — nothing is assigned here.";

    internal static string Join(string path, string member) => path.Length == 0 ? member : $"{path} › {member}";

    private List<Child> VisitMembers(GodotObject owner, Type type, string prefix, string path)
    {
        var children = new List<Child>();
        foreach (var member in ExportMembers.Of(type))
        {
            var label = member.Name.Capitalize();
            object? value;
            try
            {
                value = type.IsInstanceOfType(owner) ? member.GetValue(owner) : owner.Get(member.Name).Obj;
            }
            catch (Exception e)
            {
                _faults.Add($"{prefix}'{label}' could not be read: {(e.InnerException ?? e).Message}");
                continue;
            }

            if (member.Required != null && IsUnassigned(value))
            {
                if (member.Required.FilledByHost) { continue; }

                var fault = prefix + ConfigWarnings.EmptyRequired(member.Name);
                _faults.Add(member.Required.Consequence == null ? fault : $"{fault} {member.Required.Consequence}");
                continue;
            }

            if (member.Export != null && !IsOpenLimit(value, member.Export)
                && ResourceExts.OutOfRangeFault(label, value, member.ValueType, member.Export) is { } outOfRange)
            {
                _faults.Add(prefix + outOfRange);
            }

            children.Add(new Child(value, member.ValueType, Join(path, label)));
        }

        foreach (var (name, slot) in HandListedSlots(owner))
        {
            children.Add(new Child(slot, typeof(Resource), Join(path, name.Capitalize())));
        }
        return children;
    }

    /// <summary>Infinity in a field with no Range hint is how a limit is authored as "none".</summary>
    private static bool IsOpenLimit(object? value, ExportAttribute export)
        => export.Hint != PropertyHint.Range
           && (value is float single && float.IsInfinity(single) || value is double number && double.IsInfinity(number));

    /// <summary>
    /// A cleared text field holds an empty string, not null, so both read as unassigned here. The run-time
    /// check in <c>ValidateRequiredExports</c> stops at null.
    /// </summary>
    private static bool IsUnassigned(object? value) => value switch
    {
        null => true,
        string text => text.Length == 0,
        StringName name => name.IsEmpty,
        NodePath path => path.IsEmpty,
        _ => false,
    };

    /// <summary>
    /// The filled Resource slots an object lists by hand in <c>_GetPropertyList</c> instead of marking them
    /// [Export], which a scan for the attribute cannot see.
    /// </summary>
    private static IEnumerable<(string Name, Resource Slot)> HandListedSlots(GodotObject owner)
    {
        if (owner._GetPropertyList() is not { } listed) { yield break; }

        foreach (var property in listed)
        {
            if ((Variant.Type)property["type"].AsInt64() != Variant.Type.Object) { continue; }

            var name = property["name"].AsString();
            if (owner.Get(name).Obj is Resource slot) { yield return (name, slot); }
        }
    }

    private void AddReported(Resource resource, string prefix, bool fieldFaultFound)
    {
        try
        {
            if (resource is IResourceConfigurationWarnings own)
            {
                _faults.AddRange(own.GetResourceConfigurationWarnings().Select(fault => prefix + fault));
            }
            if (_agent != null && resource is IAgentConfigurationWarnings dependent)
            {
                _faults.AddRange(dependent.GetAgentWarnings(_agent).Select(fault => prefix + fault));
                if (_withAdvice) { _faults.AddRange(dependent.GetAgentAdvice(_agent).Select(advice => prefix + advice)); }
            }
        }
        catch (Exception e)
        {
            // A check that trips over a field already reported missing adds nothing.
            if (!fieldFaultFound) { _faults.Add($"{prefix}its own setup check failed: {e.Message}"); }
        }
    }

    private void VisitValue(Child child)
    {
        var (value, declared, path) = child;
        if (value is Variant variant) { value = variant.Obj; }
        if (value is Resource resource)
        {
            VisitResource(resource, path);
            return;
        }
        if (value is not IEnumerable items || value is string || !HoldsObjects(declared)) { return; }

        var elements = ElementTypes(declared);
        var index = 0;
        foreach (var item in items)
        {
            if (TryReadPair(item, out var key, out var entry))
            {
                VisitItem(key, elements[0], $"{path} key {index}");
                // An entry mapped to nothing is a choice ("this key, no value"); only a missing key is a slip.
                if (entry != null) { VisitItem(entry, elements[^1], $"{path}[{KeyLabel(key, index)}]"); }
            }
            else
            {
                VisitItem(item, elements[0], $"{path}[{index}]");
            }
            index++;
        }
    }

    private void VisitItem(object? item, Type declared, string path)
    {
        if (item is Variant variant) { item = variant.Obj; }
        if (item != null)
        {
            VisitValue(new Child(item, declared, path));
            return;
        }
        if (typeof(GodotObject).IsAssignableFrom(declared)) { _faults.Add(EmptySlot(path)); }
    }

    private static string KeyLabel(object? key, int index) => (key is Variant variant ? variant.Obj : key) switch
    {
        Resource resource => resource.RowLabel(),
        null => index.ToString(),
        var plain => plain.ToString() ?? index.ToString(),
    };

    /// <summary>False for packed arrays and lists of plain values, whose items can hold no fault.</summary>
    private static bool HoldsObjects(Type declared)
        => typeof(GodotObject).IsAssignableFrom(declared)
           || declared == typeof(Variant)
           || (declared != typeof(string) && typeof(IEnumerable).IsAssignableFrom(declared)
               && ElementTypes(declared).Any(HoldsObjects));

    private static Type[] ElementTypes(Type collection)
    {
        if (collection.IsArray) { return new[] { collection.GetElementType()! }; }
        if (collection.IsGenericType) { return collection.GetGenericArguments(); }
        return collection == typeof(GColl.Array) || collection == typeof(GColl.Dictionary) || collection == typeof(Variant)
            ? new[] { typeof(Variant) }
            : Type.EmptyTypes;
    }

    private static bool TryReadPair(object? item, out object? key, out object? value)
    {
        key = null;
        value = null;
        if (item?.GetType() is not { IsGenericType: true } type
            || type.GetGenericTypeDefinition() != typeof(KeyValuePair<,>)) { return false; }

        key = type.GetProperty("Key")!.GetValue(item);
        value = type.GetProperty("Value")!.GetValue(item);
        return true;
    }

    #region Test Helpers
#if TOOLS
    /// <summary>Raised for each node a walk starts from.</summary>
    internal static event Action<Node> NodeVisited = delegate { };
#endif
    #endregion
}
