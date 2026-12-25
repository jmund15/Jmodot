namespace Jmodot.Implementation.AI.BB;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.Shared;

/// <summary>The blackboard keys an Inspector can offer, and the exports it offers them on.</summary>
public static class BBKeyCatalog
{
    /// <summary>The keys of the public classes among <paramref name="types"/>, so a test's own keys stay off the list.</summary>
    public static string[] KnownKeys(IEnumerable<Type> types) => KeysIn(types.Where(type => type.IsVisible));

    /// <summary>
    /// Every key held by the <see cref="BBKeyClassAttribute"/> classes among <paramref name="types"/>, each once,
    /// in alphabetical order.
    /// </summary>
    public static string[] KeysIn(IEnumerable<Type> types)
        => types.Where(type => type.IsDefined(typeof(BBKeyClassAttribute), inherit: false))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.FieldType == typeof(StringName))
            .Select(field => field.GetValue(null)?.ToString() ?? string.Empty)
            .Where(key => key.Length > 0)
            .Distinct()
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>True when the export <paramref name="member"/> of <paramref name="type"/> carries <see cref="BBKeyAttribute"/>.</summary>
    public static bool PicksAKey(Type type, string member)
        => ExportMembers.Of(type).Any(export => export.PicksBlackboardKey && export.Name == member);
}
