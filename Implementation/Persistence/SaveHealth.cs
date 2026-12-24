namespace Jmodot.Implementation.Persistence;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>Something that happened to a save which its player loses by.</summary>
public enum SaveTrouble
{
    /// <summary>A save did not reach the disk.</summary>
    WriteFailed,

    /// <summary>A load could not use the newest save and took an older copy.</summary>
    OlderCopyLoaded,

    /// <summary>A load found a save and could use no copy of it.</summary>
    NothingLoaded,
}

/// <summary>
/// Where every save reports what its player loses by. <see cref="VersionedResourceFile{T}"/> reports by itself; a
/// save that writes another way calls <see cref="ReportWrite"/>.
/// </summary>
/// <remarks>
/// Saves load at start-up, before anything that shows a message exists, so <see cref="Listen"/> first repeats each
/// kind that already happened. Writes that keep failing are reported once, because a full disk fails them all; the
/// next failure after any save reached the disk is reported again. Each failed load is reported.
/// </remarks>
public static class SaveHealth
{
    private static readonly List<SaveTrouble> Happened = new();
    private static bool _writesFail;
    private static event Action<SaveTrouble> Reported = delegate { };

    /// <summary>
    /// Calls <paramref name="listener"/> once for each kind reported so far, then for each report until
    /// <see cref="StopListening"/>.
    /// </summary>
    public static void Listen(Action<SaveTrouble> listener)
    {
        foreach (var trouble in Happened.ToArray())
        {
            listener(trouble);
        }

        Reported += listener;
    }

    public static void StopListening(Action<SaveTrouble> listener) => Reported -= listener;

    /// <summary>Takes the result of every write of a save, successful ones too.</summary>
    public static void ReportWrite(Error result)
    {
        var alreadyFailing = _writesFail;
        _writesFail = result != Error.Ok;
        if (_writesFail && !alreadyFailing)
        {
            Report(SaveTrouble.WriteFailed);
        }
    }

    public static void ReportLoad(SaveTrouble trouble) => Report(trouble);

    private static void Report(SaveTrouble trouble)
    {
        if (!Happened.Contains(trouble))
        {
            Happened.Add(trouble);
        }

        Reported(trouble);
    }

    internal static void Reset()
    {
        _writesFail = false;
        Happened.Clear();
    }
}
