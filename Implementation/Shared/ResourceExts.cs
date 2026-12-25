// Intentionally in the global namespace for extension method discoverability.
// Multiple files use these extensions without explicit imports. Do not add a namespace declaration.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Godot;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Shared.GodotExceptions;

public static class ResourceExts
{
    /// <summary>
    /// Validates that all properties and fields marked with [RequiredExport] are not null.
    /// Call this during Resource initialization to fail-fast with a clear error if any required exports are missing.
    /// </summary>
    /// <exception cref="ResourceConfigurationException">
    /// Thrown when a [RequiredExport] property or field is null.
    /// </exception>
    /// <example>
    /// <code>
    /// [Export, RequiredExport] public Resource Config { get; set; } = null!;
    /// </code>
    /// </example>
    public static void ValidateRequiredExports(this Resource resource)
    {
        ValidateRequiredExports(resource, new HashSet<Resource>());
    }

    /// <param name="visited">
    /// Resources already being validated on this walk. A `.tres` graph may hold a cycle (A requires B
    /// requires A), which recursion alone turns into a StackOverflow — uncatchable, so it takes the
    /// process down rather than reporting a configuration error.
    /// </param>
    private static void ValidateRequiredExports(Resource resource, HashSet<Resource> visited)
    {
        if (!visited.Add(resource))
        {
            return;
        }

        foreach (var member in ExportMembers.RequiredOf(resource.GetType()))
        {
            ValidateRequiredExportMember(member.GetValue(resource), member.Name, resource, visited);
        }
    }

    /// <summary>
    /// Validates a single [RequiredExport] member's value: fails if null; recurses into a nested
    /// Resource's own [RequiredExport] members; for an enumerable (Godot.Collections.Array/typed
    /// array), fails on any null element (naming its index) and recurses into Resource elements.
    /// Recursion follows only members/elements the schema itself marks [RequiredExport] — an
    /// assigned Resource sitting behind a plain, non-required member is never walked.
    /// </summary>
    private static void ValidateRequiredExportMember(object? value, string memberName, Resource owner, HashSet<Resource> visited)
    {
        if (value == null)
        {
            throw new ResourceConfigurationException(
                $"Required export '{memberName}' must be assigned for resource {owner.DisplayLabel()}.", owner);
        }

        if (value is Resource nestedResource)
        {
            ValidateRequiredExports(nestedResource, visited);
            return;
        }

        if (value is string || value is not System.Collections.IEnumerable enumerable)
        {
            return;
        }

        var index = 0;
        foreach (var element in enumerable)
        {
            if (element == null)
            {
                throw new ResourceConfigurationException(
                    $"Required export '{memberName}[{index}]' must be assigned for resource {owner.DisplayLabel()}.", owner);
            }

            if (element is Resource nestedElement)
            {
                ValidateRequiredExports(nestedElement, visited);
            }

            index++;
        }
    }

    /// <summary>
    /// Names of every [RequiredExport] property and field on <paramref name="resource"/> whose value is
    /// null, in declaration-reflection order (properties, then fields). Never throws; empty means every
    /// required export is assigned. Unlike <see cref="ValidateRequiredExports(Resource)"/>, it lists only this resource's
    /// own members and does not walk nested Resources or collection elements; for Resources that report their
    /// own defects as messages.
    /// </summary>
    public static IReadOnlyList<string> FindMissingRequiredExports(this Resource resource)
    {
        return ExportMembers.RequiredOf(resource.GetType())
            .Where(member => member.GetValue(resource) == null)
            .Select(member => member.Name)
            .ToList();
    }

    /// <summary>
    /// Messages for every <c>[Export]</c> number on <paramref name="resource"/> the Inspector could not
    /// have produced: a non-finite <see cref="float"/> or <see cref="double"/>, one outside its
    /// <see cref="PropertyHint.Range"/> (unless the hint's <c>or_greater</c> / <c>or_less</c> flag allows that
    /// side), or a <see cref="Color"/> with a non-finite channel. Never throws; empty means every numeric
    /// export is finite and in range.
    /// </summary>
    public static IReadOnlyList<string> FindOutOfRangeExports(this Resource resource)
    {
        var messages = new List<string>();
        foreach (var member in ExportMembers.Of(resource.GetType()))
        {
            if (member.Export != null
                && OutOfRangeFault(member.Name, member.GetValue(resource), member.ValueType, member.Export) is { } message)
            {
                messages.Add(message);
            }
        }

        return messages;
    }

    /// <summary>
    /// Stores <paramref name="incoming"/> in <paramref name="slot"/> and moves the forwarding of the slot's
    /// <c>changed</c> signal to it. The outgoing value is disconnected from <paramref name="forward"/> only when
    /// none of <paramref name="otherSlots"/> still holds it; <paramref name="incoming"/> is connected once, so a
    /// re-run with the same value (a setter re-run after an editor C# reload restores exports) never
    /// double-connects. Returns false and touches nothing when the slot already holds <paramref name="incoming"/>.
    /// </summary>
    /// <remarks>Owning the store removes the store-then-rewire ordering a separate rewire call would require.</remarks>
    /// <param name="forward">An ObjectID-bound callable, <c>new Callable(owner, MethodName.X)</c>. The engine
    /// revalidates its target before every dispatch; a delegate-backed callable it cannot, so one is rejected.</param>
    /// <param name="otherSlots">Every other slot on the owner that forwards through <paramref name="forward"/>.</param>
    /// <returns>True when the slot's value changed.</returns>
    /// <exception cref="System.ArgumentException"><paramref name="forward"/> has no GodotObject target or no method name.</exception>
    /// <exception cref="System.InvalidOperationException">The engine refused to connect <paramref name="incoming"/>.</exception>
    public static bool SetForwardedSlot<T>(ref T slot, T incoming, Callable forward, params Resource?[] otherSlots)
        where T : Resource?
    {
        if (forward.Target is null || forward.Method is null || forward.Method.IsEmpty)
        {
            throw new System.ArgumentException(
                "SetForwardedSlot needs an ObjectID-bound callable (new Callable(owner, MethodName.X)); a delegate-backed callable cannot be revalidated by the engine.",
                nameof(forward));
        }

        if (ReferenceEquals(slot, incoming))
        {
            return false;
        }

        var outgoing = slot;
        Rewire(forward, outgoing, incoming, otherSlots);
        slot = incoming;
        return true;
    }

    /// <summary>
    /// A label for <paramref name="resource"/> in messages that is never empty: its path, else its name,
    /// else its type name.
    /// </summary>
    public static string DisplayLabel(this Resource resource)
    {
        if (!string.IsNullOrEmpty(resource.ResourcePath)) { return resource.ResourcePath; }
        if (!string.IsNullOrEmpty(resource.ResourceName)) { return resource.ResourceName; }
        return resource.GetType().Name;
    }

    /// <summary>
    /// What a designer calls <paramref name="resource"/>: the name its author gave it, else the words of an
    /// <see cref="Jmodot.Core.Shared.IRowText"/>, else its file's name, else its type. The label of an
    /// Inspector row, a setup warning and a log line about a Resource in a slot.
    /// </summary>
    public static string RowLabel(this Resource resource)
    {
        if (!string.IsNullOrEmpty(resource.ResourceName)) { return resource.ResourceName; }
        if (resource is Jmodot.Core.Shared.IRowText worded) { return worded.RowText; }

        var path = resource.ResourcePath;
        return string.IsNullOrEmpty(path) || path.Contains("::")
            ? resource.GetType().Name
            : path.GetFile().GetBaseName().Replace('_', ' ');
    }

    /// <summary>
    /// The ClassDB class of <paramref name="scene"/>'s root node, following an inherited scene through
    /// <see cref="SceneState.GetBaseSceneState"/> to the base that names it; null when no state in the chain names one.
    /// </summary>
    public static string? FindRootNativeClass(this PackedScene scene)
    {
        for (var state = scene.GetState(); state != null; state = state.GetBaseSceneState())
        {
            // GetNodeType(0) on a state with no nodes logs an engine index ERROR.
            if (state.GetNodeCount() == 0) { return null; }

            var rootType = state.GetNodeType(0).ToString();
            if (!string.IsNullOrEmpty(rootType)) { return rootType; }
        }

        return null;
    }

    /// <summary>
    /// True when <paramref name="scene"/>'s root class (<see cref="FindRootNativeClass"/>) is or inherits
    /// <paramref name="nativeClass"/>, a native ClassDB name; false when no state in the chain names a root.
    /// </summary>
    public static bool RootInherits(this PackedScene scene, string nativeClass)
    {
        var rootType = scene.FindRootNativeClass();
        return rootType != null && (rootType == nativeClass || ClassDB.IsParentClass(rootType, nativeClass));
    }

    /// <summary>
    /// The fault of one exported number or color under the name <paramref name="name"/>, or null when the
    /// Inspector could have produced <paramref name="value"/>. A value the engine hands back widened (a float
    /// read as a double) is judged at the precision of <paramref name="declared"/>.
    /// </summary>
    internal static string? OutOfRangeFault(string name, object? value, System.Type declared, ExportAttribute export) => value switch
    {
        float f => OutOfRangeMessage(name, f, f.ToString(CultureInfo.InvariantCulture), export, singlePrecision: true),
        double d when declared == typeof(float) => OutOfRangeFault(name, (float)d, declared, export),
        double d => OutOfRangeMessage(name, d, d.ToString(CultureInfo.InvariantCulture), export, singlePrecision: false),
        int or long => OutOfRangeMessage(name, System.Convert.ToDouble(value, CultureInfo.InvariantCulture),
            System.Convert.ToString(value, CultureInfo.InvariantCulture)!, export, singlePrecision: false),
        Color c => NonFiniteColorMessage(name, c),
        _ => null,
    };

    private static string? OutOfRangeMessage(string name, double value, string shown, ExportAttribute export, bool singlePrecision)
    {
        if (!double.IsFinite(value))
        {
            return $"'{name}' is {shown}; enter a finite number.";
        }

        if (export.Hint != PropertyHint.Range)
        {
            return null;
        }

        var fields = export.HintString.Split(',').Select(field => field.Trim()).ToArray();
        if (fields.Length < 2
            || !double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var min)
            || !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var max))
        {
            return null;
        }

        // A float export compares against float-rounded bounds: 0.3f widens to 0.30000001, above a parsed 0.3.
        if (singlePrecision)
        {
            min = (float)min;
            max = (float)max;
        }

        var belowAllowed = fields.Contains("or_less");
        var aboveAllowed = fields.Contains("or_greater");
        if ((value < min && !belowAllowed) || (value > max && !aboveAllowed))
        {
            return $"'{name}' is {shown}, outside its Inspector range {fields[0]} to {fields[1]}; re-enter it in the Inspector.";
        }

        return null;
    }

    private static string? NonFiniteColorMessage(string name, Color color)
    {
        if (float.IsFinite(color.R) && float.IsFinite(color.G) && float.IsFinite(color.B) && float.IsFinite(color.A))
        {
            return null;
        }

        return $"'{name}' has a non-finite channel ({color}); pick the color again.";
    }

    private static void Rewire(Callable forward, Resource? outgoing, Resource? incoming, Resource?[]? otherSlots)
    {
        if (incoming != null && !incoming.IsConnected(Resource.SignalName.Changed, forward))
        {
            var connected = incoming.Connect(Resource.SignalName.Changed, forward);
            if (connected != Error.Ok)
            {
                throw new System.InvalidOperationException(
                    $"SetForwardedSlot could not connect {incoming.DisplayLabel()} changed to {forward.Method}: {connected}.");
            }
        }

        if (outgoing != null && !IsHeld(outgoing, otherSlots) && outgoing.IsConnected(Resource.SignalName.Changed, forward))
        {
            outgoing.Disconnect(Resource.SignalName.Changed, forward);
        }
    }

    private static bool IsHeld(Resource resource, Resource?[]? slots)
    {
        if (slots == null)
        {
            return false;
        }

        foreach (var slot in slots)
        {
            if (ReferenceEquals(slot, resource))
            {
                return true;
            }
        }

        return false;
    }
}
