namespace Jmodot.Core.Dispositions;

/// <summary>
///     The answer to a <see cref="DispositionQuery" />. <see cref="Verdict" /> drives routing;
///     <see cref="Intensity" /> is how strongly it counts, for ranking targets or for presentation.
///     1 is full strength.
/// </summary>
public readonly struct DispositionResult
{
    public readonly Disposition Verdict;
    public readonly float Intensity;

    public DispositionResult(Disposition verdict, float intensity = 1.0f)
    {
        Verdict = verdict;
        Intensity = intensity;
    }
}
