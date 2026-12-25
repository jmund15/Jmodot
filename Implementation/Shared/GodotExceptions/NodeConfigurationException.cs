namespace Jmodot.Implementation.Shared.GodotExceptions;

using System;
using Core.Shared.GodotExceptions;
using Godot;

/// <summary>
/// Represents an error that occurs when a Node is not configured correctly
/// in the Godot editor (e.g., a required [Export] variable is not set).
/// </summary>
public class NodeConfigurationException : GodotConfigurationException
{
    /// <summary>The name of the node where the configuration error occurred; its type when it has none.</summary>
    public string NodeName => ObjectName;

    public NodeConfigurationException(string message, Node node)
        : base(message, LabelOf(node))
    {
    }

    public NodeConfigurationException(string message, Node node, Exception inner)
        : base(message, LabelOf(node), inner)
    {
    }

    private static string LabelOf(Node node)
    {
        var name = node.Name.ToString();
        return name.Length > 0 ? name : node.GetType().Name;
    }
}
