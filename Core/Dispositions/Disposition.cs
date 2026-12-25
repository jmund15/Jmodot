namespace Jmodot.Core.Dispositions;

/// <summary>
///     How one side stands toward another. Closed set: consumers branch on three genuinely different
///     routings (Hostile engages, Allied assists, Neutral ignores). Behavior lives in
///     <see cref="DispositionRule" /> subclasses; this is the data they answer with.
/// </summary>
public enum Disposition
{
    Hostile,
    Neutral,
    Allied
}
