namespace Jmodot.Core.Shared;

using Godot;

/// <summary>
/// A <see cref="Resource"/> whose validity depends on the entity it is mounted on, such as a target
/// that needs a perception manager beside the agent. The setup-fault walk
/// (<see cref="Jmodot.Implementation.Shared.ConfigWarnings.SetupFaults(Node)"/>) asks it of every exported
/// Resource under a node, so no node forwards it.
/// </summary>
public interface IAgentConfigurationWarnings
{
    /// <summary>
    /// One entry per fault that stops the Resource from working on this entity, worded without the slot path
    /// the walk adds. The Inspector shows it and an init check throws it. Empty when the entity satisfies the
    /// Resource.
    /// </summary>
    /// <param name="agent">
    /// A node of the entity: its root, or the node that holds the Resource. Reach the rest of the entity
    /// through <see cref="Jmodot.Implementation.Shared.ConfigWarnings.EntityOf"/> or
    /// <see cref="Jmodot.Implementation.Shared.ConfigWarnings.RequireEntitySibling{T}"/>, which take either.
    /// </param>
    string[] GetAgentWarnings(Node agent) => System.Array.Empty<string>();

    /// <summary>
    /// The same for a lack the run survives, such as a check that reads a target nothing here publishes. Only
    /// the Inspector shows it.
    /// </summary>
    /// <param name="agent">As in <see cref="GetAgentWarnings"/>.</param>
    string[] GetAgentAdvice(Node agent) => System.Array.Empty<string>();
}
