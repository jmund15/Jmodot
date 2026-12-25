namespace Jmodot.Core.Shared.Attributes;

using System;

/// <summary>
/// Marks a <see cref="Godot.StringName"/> export that names an existing blackboard key. The Inspector then
/// offers every key of the classes marked <see cref="BBKeyClassAttribute"/> and still takes a typed one.
/// Leave it off a field that makes up a new key, such as a cooldown channel's.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class BBKeyAttribute : Attribute;
