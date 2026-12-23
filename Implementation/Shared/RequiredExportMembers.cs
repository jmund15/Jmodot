namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// The [RequiredExport] properties and fields of a type, properties first, most-derived type first,
/// private members of base classes included. An override and the member it overrides are one member;
/// a <c>new</c> member and the one it hides are two. Resolved once per type: validation runs on
/// per-frame paths (transition checks), where repeating the attribute scan costs a measurable share
/// of every frame per entity.
/// </summary>
internal static class RequiredExportMembers
{
    internal readonly record struct Member(string Name, string? Consequence, Func<object, object?> GetValue);

    private static readonly ConcurrentDictionary<Type, Member[]> Cache = new();

    internal static IReadOnlyList<Member> For(Type type) => Cache.GetOrAdd(type, Scan);

    private static Member[] Scan(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                                   | BindingFlags.DeclaredOnly;
        var properties = new List<Member>();
        var fields = new List<Member>();
        var seenProperties = new HashSet<MethodInfo>();

        for (var level = type; level != null; level = level.BaseType)
        {
            foreach (var property in level.GetProperties(flags))
            {
                var attribute = property.GetCustomAttribute<RequiredExportAttribute>(inherit: false);
                if (attribute == null || !seenProperties.Add(RootDeclaration(property))) { continue; }

                properties.Add(new Member(property.Name, attribute.Consequence, property.GetValue));
            }

            foreach (var field in level.GetFields(flags))
            {
                var attribute = field.GetCustomAttribute<RequiredExportAttribute>(inherit: false);
                if (attribute == null) { continue; }

                fields.Add(new Member(field.Name, attribute.Consequence, field.GetValue));
            }
        }

        return properties.Concat(fields).ToArray();
    }

    private static MethodInfo RootDeclaration(PropertyInfo property)
        => (property.GetMethod ?? property.SetMethod!).GetBaseDefinition();
}
