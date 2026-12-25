namespace Jmodot.Implementation.Shared.GodotExceptions;

using System;
using Core.Shared.GodotExceptions;
using Godot;

/// <summary>
/// Represents an error that occurs when a Resource is not configured correctly
/// in the Godot editor (e.g., a required [Export] variable is not set).
/// </summary>
public class ResourceConfigurationException : GodotConfigurationException
{
    /// <summary>The name of the Resource where the configuration error occurred; its path or type when it has none.</summary>
    public string ResourceName => ObjectName;

    public ResourceConfigurationException(string message, Resource resource)
        : base(message, LabelOf(resource))
    {
    }

    public ResourceConfigurationException(string message, Resource resource, Exception inner)
        : base(message, LabelOf(resource), inner)
    {
    }

    /// <summary>For configuration a code object holds, which names no Resource of its own; it is named by its type.</summary>
    public ResourceConfigurationException(string message, object config)
        : base(message, config is Resource resource ? LabelOf(resource) : config.GetType().Name)
    {
    }

    private static string LabelOf(Resource resource)
        => string.IsNullOrEmpty(resource.ResourceName) ? resource.DisplayLabel() : resource.ResourceName;
}
