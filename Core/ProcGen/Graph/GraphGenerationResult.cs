namespace Jmodot.Core.ProcGen.Graph;

using System.Collections.Generic;

/// <summary>
///     A room graph with no positions, or why there is none. <see cref="Succeeded" /> is true when no
///     <see cref="Severity.Fatal" /> violation occurred; warnings are non-fatal.
/// </summary>
public readonly struct GraphGenerationResult
{
    private readonly IReadOnlyList<Violation>? _violations;

    internal GraphGenerationResult(
        IFloorGraph? graph,
        IReadOnlyList<Violation> violations,
        bool succeeded)
    {
        this.Graph = graph;
        this._violations = violations;
        this.Succeeded = succeeded;
    }

    /// <summary>The generated topology, or null on a fatal floor failure.</summary>
    public IFloorGraph? Graph { get; }

    /// <summary>All violations encountered (fatal and advisory).</summary>
    public IReadOnlyList<Violation> Violations => this._violations ?? System.Array.Empty<Violation>();

    /// <summary>True iff generation produced a usable result (no fatal violation).</summary>
    public bool Succeeded { get; }
}
