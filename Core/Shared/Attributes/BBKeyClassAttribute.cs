namespace Jmodot.Core.Shared.Attributes;

using System;

/// <summary>
/// Marks a public static class whose public <see cref="Godot.StringName"/> fields are blackboard keys. Its keys
/// appear in the list of every <see cref="BBKeyAttribute"/> export, so a game adds its own without Jmodot
/// naming it.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class BBKeyClassAttribute : Attribute;
