namespace Jmodot.Core.ProcGen.Graph;

using System.Collections.Generic;
using Godot;

/// <summary>
///     The reusable "kind" of a node — its identity and the set of ports it exposes.
///     Many <see cref="IGraphNode" /> instances may share one template. Carries no
///     game semantics and no coordinates.
/// </summary>
public interface INodeTemplate
{
    /// <summary>Identifier of this template (e.g. "combat_room", "junction").</summary>
    StringName TemplateId { get; }

    /// <summary>
    ///     The connection points this template exposes. A drawn room may be entered by any door that fits; a pinned room, or
    ///     a pin's required neighbour, by its first that does, so the door order says which side of a set piece is its front.
    /// </summary>
    IReadOnlyList<IGraphPort> Ports { get; }

    /// <summary>
    ///     The kind of room this template is (<see cref="TemplateRole.Body" /> or <see cref="TemplateRole.Connector" />).
    ///     Engine-readable so a rule can bias by kind without downcasting to a concrete template type.
    /// </summary>
    TemplateRole Role { get; }
}
