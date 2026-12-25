namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// The Inspector-facing members of a type: every [Export] or [RequiredExport] property and field,
/// properties first, most-derived type first, private members of base classes included. An override and
/// the member it overrides are one member; a <c>new</c> member and the one it hides are two. Resolved
/// once per type: required-field validation runs on per-frame paths (transition checks), where repeating
/// the attribute scan costs a measurable share of every frame per entity.
/// </summary>
internal static class ExportMembers
{
    /// <param name="Name">The member's C# name, which is also its serialized property name.</param>
    /// <param name="ValueType">The declared type of the member.</param>
    /// <param name="Export">The member's [Export], or null when only [RequiredExport] marks it.</param>
    /// <param name="Required">The member's [RequiredExport], or null when an empty value is legal.</param>
    /// <param name="PicksBlackboardKey">True when the member carries [BBKey].</param>
    /// <param name="GetValue">Reads the member off an instance of the declaring type.</param>
    internal readonly record struct Member(
        string Name, Type ValueType, ExportAttribute? Export, RequiredExportAttribute? Required, bool PicksBlackboardKey,
        Func<object, object?> GetValue);

    private readonly record struct Members(Member[] All, Member[] Required);

    private static readonly ConcurrentDictionary<Type, Members> Cache = new();

    internal static IReadOnlyList<Member> Of(Type type) => Cache.GetOrAdd(type, Scan).All;

    internal static IReadOnlyList<Member> RequiredOf(Type type) => Cache.GetOrAdd(type, Scan).Required;

    private static Members Scan(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                                   | BindingFlags.DeclaredOnly;
        var properties = new List<Member>();
        var fields = new List<Member>();
        var indexByRoot = new Dictionary<MethodInfo, int>();

        for (var level = type; level != null; level = level.BaseType)
        {
            foreach (var property in level.GetProperties(flags))
            {
                var export = property.GetCustomAttribute<ExportAttribute>(inherit: false);
                var required = property.GetCustomAttribute<RequiredExportAttribute>(inherit: false);
                if (export == null && required == null) { continue; }

                var picksKey = property.IsDefined(typeof(BBKeyAttribute), inherit: false);
                var root = RootDeclaration(property);
                if (indexByRoot.TryGetValue(root, out var index))
                {
                    var known = properties[index];
                    properties[index] = known with
                    {
                        Export = known.Export ?? export,
                        Required = known.Required ?? required,
                        PicksBlackboardKey = known.PicksBlackboardKey || picksKey,
                    };
                    continue;
                }

                indexByRoot[root] = properties.Count;
                properties.Add(new Member(property.Name, property.PropertyType, export, required, picksKey, property.GetValue));
            }

            foreach (var field in level.GetFields(flags))
            {
                var export = field.GetCustomAttribute<ExportAttribute>(inherit: false);
                var required = field.GetCustomAttribute<RequiredExportAttribute>(inherit: false);
                if (export == null && required == null) { continue; }

                var picksKey = field.IsDefined(typeof(BBKeyAttribute), inherit: false);
                fields.Add(new Member(field.Name, field.FieldType, export, required, picksKey, field.GetValue));
            }
        }

        var all = properties.Concat(fields).ToArray();
        return new Members(all, all.Where(member => member.Required != null).ToArray());
    }

    private static MethodInfo RootDeclaration(PropertyInfo property)
        => (property.GetMethod ?? property.SetMethod!).GetBaseDefinition();
}
