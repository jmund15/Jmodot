namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// The [RequiredExport] properties and fields of a type, properties first, most-derived type first.
/// Each level's declared members are read, so private members of base classes are included. An
/// override and the member it overrides are one member; a <c>new</c> member and the one it hides are
/// two. Resolved once per type: validation runs on per-frame paths (transition checks), where
/// repeating the attribute scan costs a measurable share of every frame per entity.
/// </summary>
internal static class RequiredExportMembers
{
    internal readonly record struct Member(string Name, Func<object, object?> GetValue, string? Consequence);

    private static readonly ConcurrentDictionary<Type, Member[]> Cache = new();

    internal static IReadOnlyList<Member> For(Type type) => Cache.GetOrAdd(type, Scan);

    private static Member[] Scan(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                                   | BindingFlags.DeclaredOnly;
        var levels = new List<Type>();
        for (var level = type; level != null && level.Assembly != typeof(Godot.GodotObject).Assembly; level = level.BaseType)
        {
            levels.Add(level);
        }

        var members = new List<Member>();
        var seenProperties = new HashSet<MethodInfo>();
        foreach (var property in levels.SelectMany(level => level.GetProperties(flags)))
        {
            var attribute = property.GetCustomAttribute<RequiredExportAttribute>(inherit: false);
            if (attribute == null || !seenProperties.Add(RootDeclaration(property))) { continue; }

            members.Add(new Member(property.Name, property.GetValue, attribute.Consequence));
        }

        foreach (var field in levels.SelectMany(level => level.GetFields(flags)))
        {
            var attribute = field.GetCustomAttribute<RequiredExportAttribute>(inherit: false);
            if (attribute == null) { continue; }

            members.Add(new Member(field.Name, field.GetValue, attribute.Consequence));
        }

        return members.ToArray();
    }

    private static MethodInfo RootDeclaration(PropertyInfo property)
        => (property.GetMethod ?? property.SetMethod!).GetBaseDefinition();
}
