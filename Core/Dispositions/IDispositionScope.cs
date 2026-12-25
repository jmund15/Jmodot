namespace Jmodot.Core.Dispositions;

/// <summary>
///     The table in force in one place (a floor, a scenario). Null means the project's own resolver answers
///     instead. Implementers memoize the resolver once the project's resolver exists and never mutate it
///     afterwards, so every reader in the scope sees the same chain.
/// </summary>
public interface IDispositionScope
{
    DispositionResolver? DispositionResolver { get; }
}
