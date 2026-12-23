namespace Jmodot.Core.Persistence;

using System;
using Godot;

/// <summary>
/// Contract for a single-payload user-data save repository (settings, meta-progression, etc.).
/// </summary>
/// <remarks>
/// One repository owns one persisted artifact. Implementations live in the consuming project
/// (e.g. <c>PushinPotions/Global/Persistence/</c>) — Jmodot ships the contract and the
/// low-level atomic I/O utilities, not domain-specific repositories.
/// <para>
/// <see cref="Load"/> is expected to return a fresh in-memory representation; whether that
/// means parsing a stored file, returning a cached instance, or producing a default payload
/// when <see cref="HasSavedData"/> is <c>false</c> is up to the implementation.
/// </para>
/// <para>
/// A stored file the build cannot use is not an error to the caller: <see cref="Load"/> returns an
/// earlier copy or the default. It may move files on disk to do so.
/// </para>
/// <para>
/// <see cref="DataChanged"/> fires after a successful <see cref="Save"/> with the saved data,
/// to let UI / autoload consumers refresh without re-reading from disk.
/// </para>
/// </remarks>
/// <typeparam name="T">The persisted payload type. Reference type only.</typeparam>
public interface ISaveRepository<T> where T : class
{
    /// <summary>True when a copy of the artifact exists on disk for <see cref="Load"/> to read.</summary>
    bool HasSavedData { get; }

    /// <summary>Returns the persisted payload, or a fresh default when no stored copy is usable.</summary>
    T Load();

    /// <summary>
    /// Atomically persists <paramref name="data"/>. Returns <see cref="Error.Ok"/> once it is on disk, after firing
    /// <see cref="DataChanged"/>. A failed write returns its error and fires nothing, so a caller that is about to
    /// discard the live state must check the result.
    /// </summary>
    Error Save(T data);

    /// <summary>
    /// Removes every copy a later <see cref="Load"/> could read. Returns the first error, after which a copy can still
    /// be there, and <see cref="Error.Ok"/> when nothing exists.
    /// </summary>
    Error Delete();

    /// <summary>
    /// Fires after a successful <see cref="Save"/> with the saved payload. Implementers MUST
    /// initialize with <c>= delegate { };</c> per project convention (csharp_patterns.md) to skip
    /// per-fire null checks.
    /// </summary>
    event Action<T>? DataChanged;
}
