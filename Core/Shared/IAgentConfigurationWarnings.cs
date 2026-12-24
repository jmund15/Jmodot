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
    /// One entry per fault the entity <paramref name="agent"/> causes, worded without the slot path
    /// the walk adds. Empty when the entity satisfies the Resource.
    /// </summary>
    string[] GetAgentWarnings(Node agent);
}
