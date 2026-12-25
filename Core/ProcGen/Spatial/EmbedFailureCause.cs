namespace Jmodot.Core.ProcGen.Spatial;

/// <summary>
///     Typed cause for a failed embed, carried on <see cref="FloorEmbedResult" />. The pipeline maps
///     <c>(FailureCause, FailingNodeId)</c> onto <see cref="Graph.Violation" /> at publish — that
///     mapping site is the only place embed failures become violations. The pipeline draws the floor again after any of
///     them, up to its attempt budget.
/// </summary>
public enum EmbedFailureCause
{
    /// <summary>A cycle provably cannot close on the integer grid for the assigned templates (mod-2 residue / geometric floor).</summary>
    ClosureParity,

    /// <summary>The search exhausted its repair budget on occupancy or envelope conflicts.</summary>
    SpaceTight,

    /// <summary>The search exhausted its repair budget with no geometrically compatible pose/port binding.</summary>
    NoBinding,
}
