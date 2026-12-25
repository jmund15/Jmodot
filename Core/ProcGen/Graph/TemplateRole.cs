namespace Jmodot.Core.ProcGen.Graph;

/// <summary>
///     The kind of room a node template is. A plain CLR enum so the graph kernel stays pure-CLR. Engine-readable on
///     <see cref="INodeTemplate" /> so a rule can bias by kind without downcasting to a concrete template type.
/// </summary>
public enum TemplateRole
{
    /// <summary>A main room, the default.</summary>
    Body = 0,

    /// <summary>A corridor or another room that joins main rooms.</summary>
    Connector,
}
