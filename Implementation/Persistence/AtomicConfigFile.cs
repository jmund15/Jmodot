namespace Jmodot.Implementation.Persistence;

using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
/// Atomic write / corrupt-tolerant read utilities for Godot <see cref="ConfigFile"/>
/// instances persisted under <c>user://</c>.
/// </summary>
/// <remarks>
/// Shares the (write tmp, delete destination, rename tmp → destination) recipe with
/// <see cref="AtomicResourceFile"/>; low-level path / rename / cleanup primitives live in
/// <see cref="AtomicFileHelper"/>. The same Windows-atomicity caveat applies. On
/// <see cref="LoadOrCreate"/> an unreadable file is set aside under <c>.corrupt</c>
/// (<see cref="AtomicFileHelper.SetAside"/>), and a fresh empty <see cref="ConfigFile"/> is returned. When it cannot
/// be set aside it stays in place, and the caller must not save over it.
/// A load that found a file and read nothing goes to <see cref="SaveHealth"/>.
/// <see cref="LoadOrCreate"/> and <see cref="SaveAtomic"/> first finish a write that was interrupted after the delete.
/// </remarks>
public static class AtomicConfigFile
{
    private const string LogTag = "AtomicConfigFile";

    /// <summary>
    /// The config at <paramref name="userPath"/>, or an empty one. A file that gives no value counts as unreadable:
    /// <see cref="ConfigFile"/> accepts random bytes and other formats without an error and reads nothing from them.
    /// </summary>
    public static ConfigFile LoadOrCreate(string userPath)
    {
        // Setting an unreadable file aside can uncover the temp copy of an interrupted write, which is read next.
        string marker;
        var found = false;
        do
        {
            if (AtomicFileHelper.RecoverTemp(userPath, AtomicFileHelper.LoadRetryCount) is { } recoveryErr)
            {
                JmoLogger.Warning(LogTag, $"[Persistence:ConfigIO] LoadOrCreate: recovering an interrupted write of '{userPath}': {recoveryErr}");
            }

            var err = AtomicFileHelper.CheckReadable(userPath, AtomicFileHelper.LoadRetryCount);
            if (err == Error.FileNotFound)
            {
                break;
            }

            found = true;
            marker = err == Error.Ok ? AtomicFileHelper.CorruptMarker : AtomicFileHelper.UnopenedMarker;

            // One instance per attempt, because a failed Load can leave partial values behind.
            var cfg = new ConfigFile();
            if (err == Error.Ok)
            {
                err = cfg.Load(userPath);
            }

            if (err == Error.Ok && cfg.GetSections().Length > 0)
            {
                return cfg;
            }

            JmoLogger.Warning(LogTag, $"[Persistence:ConfigIO] LoadOrCreate: no value could be read from '{userPath}' ({err})");
        }
        while (AtomicFileHelper.SetAside(userPath, marker, LogTag) == Error.Ok);

        if (found)
        {
            SaveHealth.ReportLoad(SaveTrouble.NothingLoaded);
        }

        return new ConfigFile();
    }

    public static Error SaveAtomic(ConfigFile cfg, string userPath)
    {
        // The temp copy of an interrupted write can be the only good copy, so it takes its place before this write uses its name.
        var recoveryErr = AtomicFileHelper.RecoverTemp(userPath) ?? Error.Ok;
        if (recoveryErr != Error.Ok)
        {
            JmoLogger.Warning(LogTag, $"[Persistence:ConfigIO] SaveAtomic: could not finish the interrupted write of '{userPath}': {recoveryErr}; nothing written");
            return recoveryErr;
        }

        var tmpPath = AtomicFileHelper.MakeTempPath(userPath);

        var text = cfg.EncodeToText();
        var saveErr = AtomicFileHelper.WriteText(tmpPath, text);
        if (saveErr == Error.Ok && FileAccess.GetFileAsString(tmpPath) != text)
        {
            saveErr = Error.FileCantWrite;
        }

        if (saveErr != Error.Ok)
        {
            AtomicFileHelper.CleanupTemp(tmpPath);
            JmoLogger.Warning(LogTag, $"[Persistence:ConfigIO] SaveAtomic: could not write '{tmpPath}': {saveErr}");
            return saveErr;
        }

        var delErr = AtomicFileHelper.RemoveWithRetry(userPath);
        if (delErr != Error.Ok)
        {
            AtomicFileHelper.CleanupTemp(tmpPath);
            JmoLogger.Warning(LogTag, $"[Persistence:ConfigIO] SaveAtomic: failed to delete destination '{userPath}': {delErr} (tmp cleaned)");
            return delErr;
        }

        var renameErr = AtomicFileHelper.RenameWithRetry(tmpPath, userPath);
        if (renameErr != Error.Ok)
        {
            // Preserve tmp: the destination is already deleted, and LoadOrCreate recovers from the tmp.
            JmoLogger.Warning(LogTag, $"[Persistence:ConfigIO] SaveAtomic: rename '{tmpPath}' -> '{userPath}' failed after {AtomicFileHelper.RenameRetryCount} retries: {renameErr}; tmp preserved at '{tmpPath}'");
            return renameErr;
        }

        return Error.Ok;
    }
}
