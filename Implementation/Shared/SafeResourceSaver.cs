namespace Jmodot.Implementation.Shared;

using System.Collections.Generic;
using Godot;
using Godot.Collections;

/// <summary>
/// Guarded replacement for <see cref="ResourceSaver.Save(Resource, string, ResourceSaver.SaverFlags)"/>.
/// Walks everything the write would SERIALIZE — the resource plus its inline sub-resources — and
/// REFUSES the save when any of them is a bare <c>Godot.Resource</c> with no script attached.
/// </summary>
/// <remarks>
/// That shape is the script-bind-failure signature: when a C# script fails to bind (the editor-only
/// [Tool]-cascade gap, a hot-reload race, an engine upgrade meeting a stale assembly) the instance
/// still loads — as a bare <c>Godot.Resource</c> that has silently dropped its script line and every
/// typed property. Writing such a graph back is how a transient load failure becomes permanent data
/// loss on disk. Refusing is always correct: the in-memory copy is already lossy, so the file is the
/// better one.
/// <para>
/// Scriptless ENGINE types (Curve, Gradient, SpriteFrames, …) are not bare <c>Godot.Resource</c> —
/// their C# wrapper is the concrete engine type — so they pass. A resource carrying a GDScript also
/// passes: it surfaces as <c>Godot.Resource</c> in C# (no generated wrapper) but reports a script,
/// which a stripped resource never does.
/// </para>
/// </remarks>
public static class SafeResourceSaver
{
    public static Error Save(Resource resource, string path, ResourceSaver.SaverFlags flags = ResourceSaver.SaverFlags.None)
    {
        var offender = FindBareResource(resource);
        if (offender != null)
        {
            JmoLogger.Error(resource,
                $"[SafeResourceSaver] Refusing to save '{path}': '{offender}' is a bare Godot.Resource with no " +
                "script — its script binding was lost, and saving would write that loss to disk.");
            return Error.InvalidData;
        }

        return ResourceSaver.Save(resource, path, flags);
    }

    /// <summary>
    /// Breadth-first walk of every storage-flagged property (including through Arrays and Dictionaries).
    /// Returns a property-path locator for the first bare resource found, or null when the graph is clean.
    /// </summary>
    private static string? FindBareResource(Resource root)
    {
        var visited = new HashSet<ulong> { root.GetInstanceId() };
        var queue = new Queue<(Resource Resource, string Locator)>();
        queue.Enqueue((root, string.IsNullOrEmpty(root.ResourcePath) ? "<root>" : root.ResourcePath));

        while (queue.Count > 0)
        {
            var (current, locator) = queue.Dequeue();
            if (IsBare(current)) { return locator; }

            // A PackedScene's storage property is the engine's opaque scene bundle, not authoring
            // data — descending into it yields engine internals and false positives.
            if (current is PackedScene) { continue; }

            foreach (Dictionary property in current.GetPropertyList())
            {
                if (!property.TryGetValue("usage", out var usage)) { continue; }
                if (((PropertyUsageFlags)usage.AsInt64() & PropertyUsageFlags.Storage) == 0) { continue; }
                if (!property.TryGetValue("name", out var nameVariant)) { continue; }

                var name = nameVariant.AsString();
                Walk(current.Get(name), $"{locator}.{name}");
            }
        }

        return null;

        // Only resources serialized INTO this file matter: an inline sub-resource has no standalone
        // path (or a "file.tres::id" one). An external reference is written as a path and its own
        // content is untouched by this save, so a defect there is not this save's to cause.
        void Enqueue(Resource? resource, string locator)
        {
            if (resource == null) { return; }
            if (!string.IsNullOrEmpty(resource.ResourcePath) && !resource.ResourcePath.Contains("::")) { return; }
            if (!visited.Add(resource.GetInstanceId())) { return; }
            queue.Enqueue((resource, locator));
        }

        void Walk(Variant value, string locator)
        {
            switch (value.VariantType)
            {
                case Variant.Type.Object:
                    Enqueue(value.AsGodotObject() as Resource, locator);
                    return;
                case Variant.Type.Array:
                    var array = value.AsGodotArray();
                    for (int i = 0; i < array.Count; i++) { Walk(array[i], $"{locator}[{i}]"); }
                    return;
                case Variant.Type.Dictionary:
                    foreach (var (key, entry) in value.AsGodotDictionary())
                    {
                        Walk(key, $"{locator}<key>");
                        Walk(entry, $"{locator}[{key}]");
                    }
                    return;
            }
        }
    }

    // A bare Godot.Resource carrying no script is the strip signature. The script probe keeps a
    // GDScript-backed resource (also surfaced as Godot.Resource in C#) out of the refusal set.
    private static bool IsBare(Resource resource)
        => resource.GetType() == typeof(Resource) && resource.GetScript().VariantType == Variant.Type.Nil;
}
