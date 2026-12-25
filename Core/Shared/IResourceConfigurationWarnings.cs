namespace Jmodot.Core.Shared;

/// <summary>
/// Author-time configuration warnings for a <see cref="Resource"/>.
/// </summary>
/// <remarks>
/// <para>
/// Godot asks only a <see cref="Node"/> for configuration warnings, never a Resource. The setup-fault walk
/// (<see cref="Jmodot.Implementation.Shared.ConfigWarnings.SetupFaults(Node)"/>) asks every exported Resource
/// under a node, at any depth, so implementing this is enough to be heard.
/// </para>
/// <para>
/// Report only what this Resource alone can know. The walk itself reports an unassigned
/// <see cref="Attributes.RequiredExportAttribute"/> member, an empty list slot and a number outside its
/// Inspector range, and it visits the Resources in this one's slots, so none of those is repeated or forwarded here.
/// </para>
/// <para>
/// This runs in the editor: it may read exported values and nothing that needs a running game.
/// </para>
/// </remarks>
public interface IResourceConfigurationWarnings
{
    /// <summary>
    /// One entry per distinct authoring fault, each naming the Inspector label its author would
    /// look for and what the Resource does instead. Empty when the Resource is fully authored.
    /// </summary>
    string[] GetResourceConfigurationWarnings();
}
