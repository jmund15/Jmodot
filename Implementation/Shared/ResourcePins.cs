namespace Jmodot.Implementation.Shared;

using System.Collections.Generic;
using Godot;

/// <summary>
/// Loads a scene or resource by path and keeps it for the rest of the process. Use it for every load by path in play,
/// a level's scene included: <c>GD.Load</c> and <c>ResourceLoader.Load</c> drop what they load.
/// </summary>
/// <remarks>
/// A <see cref="Resource"/> with a C# script that nothing in the engine holds any more is held only by its C# object. If
/// the collector takes that object and the file is loaded again before the object is finalized, a debug build of the
/// engine dies with <c>FATAL: Condition "gchandle.is_released()" is true.</c>, and a release build goes on with null or
/// with a resource whose exported values are all defaults (Godot #83762). A level's scene leads to this by itself:
/// leaving the level drops every resource only that level uses, and entering it again loads them. Dropping what a scan
/// or a type test loads does the same. A kept scene keeps all it refers to, so nothing is collected. The cost is its
/// memory.
/// </remarks>
public static class ResourcePins
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Resource> ByPath = new();
    private static readonly HashSet<Resource> Held = new();
    private static readonly HashSet<string> Ahead = new();

    /// <summary>
    /// Starts loading <paramref name="path"/> on a background thread. The next <see cref="Load(string, string?, ResourceLoader.CacheMode)"/>
    /// of it takes that result and waits only for what is left; asking again, or for a path already loaded, does nothing.
    /// </summary>
    public static void LoadAhead(string path)
    {
        lock (Gate)
        {
            if (ByPath.ContainsKey(path) || !Ahead.Add(path)) { return; }
        }

        if (ResourceLoader.LoadThreadedRequest(path) == Error.Ok) { return; }

        lock (Gate) { Ahead.Remove(path); }
    }

    /// <summary>
    /// The resource at <paramref name="path"/>, typed, or null when the path does not load. <c>Reuse</c> loads return
    /// the one pinned instance per path; <c>Ignore</c> and <c>Replace</c> loads return a fresh load that is pinned too.
    /// </summary>
    /// <exception cref="System.InvalidCastException">The path loads a resource that is not a <typeparamref name="T"/>.</exception>
    public static T Load<T>(string path, string? typeHint = null,
        ResourceLoader.CacheMode cacheMode = ResourceLoader.CacheMode.Reuse) where T : class
        => (T)(object)Load(path, typeHint, cacheMode)!;

    /// <inheritdoc cref="Load{T}"/>
    public static Resource? Load(string path, string? typeHint = null,
        ResourceLoader.CacheMode cacheMode = ResourceLoader.CacheMode.Reuse)
    {
        bool ahead = false;
        if (cacheMode == ResourceLoader.CacheMode.Reuse)
        {
            lock (Gate)
            {
                if (ByPath.TryGetValue(path, out var pinned)) { return pinned; }
                ahead = Ahead.Remove(path);
            }
        }

        var loaded = ahead ? ResourceLoader.LoadThreadedGet(path) : ResourceLoader.Load(path, typeHint, cacheMode);
        if (loaded == null) { return null; }

        lock (Gate)
        {
            Held.Add(loaded);
            if (cacheMode == ResourceLoader.CacheMode.Reuse) { ByPath[path] = loaded; }
        }
        return loaded;
    }

    /// <summary>The result of a finished <c>ResourceLoader.LoadThreadedRequest</c> for <paramref name="path"/>, pinned.</summary>
    public static Resource? LoadThreadedGet(string path)
    {
        var loaded = ResourceLoader.LoadThreadedGet(path);
        if (loaded == null) { return null; }

        lock (Gate) { Held.Add(loaded); }
        return loaded;
    }
}
