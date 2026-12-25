namespace Jmodot.Core.ProcGen.Graph;

/// <summary>
///     A single topology-feasibility problem reported by the generator. <see cref="Detail" /> is written by the
///     library, so it describes the topology problem and never a concept of the game.
/// </summary>
public readonly struct Violation
{
    public Violation(ViolationKind reason, Severity severity, string detail)
    {
        this.Reason = reason;
        this.Severity = severity;
        this.Detail = detail;
    }

    /// <summary>The class of constraint violated.</summary>
    public ViolationKind Reason { get; }

    /// <summary>Whether this violation is fatal (result unusable) or a non-fatal advisory.</summary>
    public Severity Severity { get; }

    /// <summary>Engine-authored, PP-free description of the problem.</summary>
    public string Detail { get; }

    public override string ToString() => $"{this.Reason} ({this.Severity}): {this.Detail}";
}
