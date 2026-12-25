namespace Jmodot.Tools.EditorHelp;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;

/// <summary>
/// The C# types of a set of assemblies, and which of them an edited object is. A script that does not run
/// in the editor leaves its object as a plain engine class there, so only the script's path names the type.
/// </summary>
public sealed class ScriptTypes
{
    private readonly Dictionary<string, Type> _byPath = new();

    public ScriptTypes(IEnumerable<Assembly> assemblies)
    {
        All = assemblies.Distinct().SelectMany(Loadable).ToArray();
        foreach (var type in All)
        {
            if (type.GetCustomAttribute<ScriptPathAttribute>(inherit: false) is { } script) { _byPath[script.Path] = type; }
        }
    }

    public IReadOnlyList<Type> All { get; }

    /// <summary>The type declared by the script at <paramref name="path"/>, or null when none here is.</summary>
    public Type? FindByPath(string path) => _byPath.GetValueOrDefault(path);

    /// <summary>The C# type <paramref name="edited"/> is written as, or null when it has no C# script.</summary>
    public Type? FindFor(GodotObject edited)
    {
        if (RunsInEditor(edited)) { return edited.GetType(); }
        return edited.GetScript().As<Script>() is { } script ? FindByPath(script.ResourcePath) : null;
    }

    /// <summary>False for an object the editor holds as its plain engine class.</summary>
    public static bool RunsInEditor(GodotObject edited) => edited.GetType().Assembly != typeof(GodotObject).Assembly;

    private static IEnumerable<Type> Loadable(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); }
    }
}
