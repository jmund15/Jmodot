namespace Jmodot.Core.ProcGen.Graph;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.Shared;

/// <summary>
///     A designer-authored forced placement: a node <see cref="Template" /> pinned at the spine
///     position resolved by its <see cref="Anchor" />. What a pin needs depends on the slot it sits in,
///     so the floor's setup check reports a missing room or anchor.
/// </summary>
[GlobalClass, Tool]
public sealed partial class PinnedPlacement : Resource, IResourceConfigurationWarnings
{
    /// <summary>
    ///     The pinned node template. Exported as a base <see cref="Resource" /> because Godot cannot
    ///     export the <see cref="INodeTemplate" /> interface; the engine reads it through
    ///     <see cref="AsNodeTemplate" />.
    /// </summary>
    [Export] public Resource? Template { get; private set; }

    /// <summary>Where on the main path this room goes. Leave empty in the entrance and exit slots.</summary>
    [Export] public PinAnchor? Anchor { get; private set; }

    /// <summary>
    ///     REQUIRED rooms attached directly adjacent to the pinned node (set-piece flanks — "the
    ///     heart chamber with a key room on either side"). Each entry must be an
    ///     <see cref="INodeTemplate" />; the generator attaches every one
    ///     as a dead-end neighbor with <see cref="EdgeProvenanceKind.PinnedNeighbor" /> provenance,
    ///     and fails the floor as PinUnsatisfiable when the pinned template cannot host them all.
    /// </summary>
    [Export] public Godot.Collections.Array<Resource?> RequiredNeighbors { get; private set; } = new();

    /// <summary>
    ///     Lock the door that leads on from this room. Loops never cross it. Ignored on the exit room,
    ///     which no door leads on from.
    /// </summary>
    [Export] public bool GateExitEdge { get; private set; }

    /// <summary><see cref="Template" /> viewed through the engine contract, or null if unset / not a template.</summary>
    public INodeTemplate? AsNodeTemplate => this.Template as INodeTemplate;

    /// <summary>
    ///     <see cref="RequiredNeighbors" /> as rooms. A slot that is empty or holds no room is not listed here, but the
    ///     setup check reports it and no floor is made until it is filled.
    /// </summary>
    public IReadOnlyList<INodeTemplate> RequiredNeighborTemplates =>
        this.RequiredNeighbors.OfType<INodeTemplate>().ToList();

    /// <inheritdoc />
    public string[] GetResourceConfigurationWarnings()
        => this.RequiredNeighbors
            .Select((room, i) => room is null or INodeTemplate ? null : $"'Required Neighbors' entry {i} is not a room.")
            .OfType<string>()
            .ToArray();

    #region Test Helpers
#if TOOLS
    internal void SetTemplate(Resource? value) => this.Template = value;
    internal void SetAnchor(PinAnchor? value) => this.Anchor = value;
    internal void SetRequiredNeighbors(Godot.Collections.Array<Resource?> value) => this.RequiredNeighbors = value;
    internal void SetGateExitEdge(bool value) => this.GateExitEdge = value;
#endif
    #endregion
}
