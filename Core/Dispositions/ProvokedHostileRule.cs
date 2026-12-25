namespace Jmodot.Core.Dispositions;

using Godot;

/// <summary>
///     The verdict stays <see cref="UnprovokedVerdict" /> until the target's side has attacked the
///     observer's side, as recorded in <see cref="DispositionQuery.Grudges" />. No ledger reads as
///     unprovoked. A narrower static row carves a hostile-on-sight exception out of a provocable side,
///     because the most specific row wins.
/// </summary>
[GlobalClass, Tool]
public partial class ProvokedHostileRule : DispositionRule
{
    /// <summary>The attitude until the target side provokes this one. After that it is Hostile.</summary>
    [Export] public Disposition UnprovokedVerdict { get; private set; } = Disposition.Neutral;
    /// <summary>
    /// How strongly the attitude counts when a creature chooses between targets. Larger values are picked over
    /// smaller ones.
    /// </summary>
    [Export(PropertyHint.Range, "0.0,2.0,0.05")] public float Intensity { get; private set; } = 1.0f;

    public override DispositionResult Evaluate(in DispositionQuery query)
        => query.Grudges?.IsProvoked(query.Observer, query.Target) == true
            ? new DispositionResult(Disposition.Hostile, Intensity)
            : new DispositionResult(UnprovokedVerdict, Intensity);

    #region Test Helpers
#if TOOLS
    internal void SetUnprovokedVerdict(Disposition value) => UnprovokedVerdict = value;
#endif
    #endregion
}
