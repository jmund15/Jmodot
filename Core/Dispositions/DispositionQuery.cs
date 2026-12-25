namespace Jmodot.Core.Dispositions;

using Jmodot.Core.Identification;

/// <summary>
///     One question for a <see cref="DispositionResolver" />: how does <paramref name="Observer" /> stand
///     toward <paramref name="Target" />?
/// </summary>
/// <param name="Grudges">The observer's own grudges, scoped by the caller. Null reads as unprovoked.</param>
public readonly record struct DispositionQuery(Category Observer, Category Target, ProvocationLedger? Grudges = null);
