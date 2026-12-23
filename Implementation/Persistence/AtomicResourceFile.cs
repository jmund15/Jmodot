namespace Jmodot.Implementation.Persistence;

using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
/// Atomic write / read / delete utilities for Godot <see cref="Resource"/> instances
/// persisted under <c>user://</c>.
/// </summary>
/// <remarks>
/// <para>
/// "Atomic" here means: <c>WriteAtomic</c> never leaves the target file in a partially-written state.
/// On POSIX this is true atomicity via <c>rename(2)</c>. On Windows the recipe degrades to
/// (write tmp, delete destination, rename tmp → destination) because
/// <c>DirAccess.RenameAbsolute</c> wraps <c>MoveFileEx</c> without <c>MOVEFILE_REPLACE_EXISTING</c>
/// — a crash between the delete and rename leaves the previous file deleted and the new content
/// at <c>&lt;path&gt;.tmp</c>. <see cref="ReadIfExists{T}"/> recovers that interrupted state
/// on the next load. A write that keeps a backup renames the previous file to
/// <see cref="AtomicFileHelper.MakeBackupPath"/> in place of the delete.
/// </para>
/// <para>
/// Low-level path / rename / cleanup primitives live in <see cref="AtomicFileHelper"/>
/// (shared with <see cref="AtomicConfigFile"/>). A retry loop
/// (<see cref="AtomicFileHelper.RenameRetryCount"/>× / <see cref="AtomicFileHelper.RenameRetryDelayMs"/>ms)
/// around the rename rides out transient <c>ERROR_SHARING_VIOLATION</c> from Windows antivirus
/// scan-on-close handles.
/// </para>
/// </remarks>
public static class AtomicResourceFile
{
    private const string LogTag = "AtomicResourceFile";

    /// <summary>
    /// Writes <paramref name="resource"/> through a temp copy. With <paramref name="keepBackup"/> the previous file
    /// replaces the backup unread, so the caller first moves aside a file that must not become one.
    /// </summary>
    public static Error WriteAtomic<T>(T resource, string userPath, bool keepBackup = false) where T : Resource
    {
        var tmpPath = AtomicFileHelper.MakeTempPath(userPath);

        var saveErr = ResourceSaver.Save(resource, tmpPath);
        if (saveErr != Error.Ok)
        {
            AtomicFileHelper.CleanupTemp(tmpPath);
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] WriteAtomic: ResourceSaver.Save failed for '{tmpPath}': {saveErr}");
            return saveErr;
        }

        if (FileAccess.FileExists(userPath))
        {
            var clearErr = keepBackup ? MoveToBackup(userPath) : RemoveIfPresent(userPath);
            if (clearErr != Error.Ok)
            {
                AtomicFileHelper.CleanupTemp(tmpPath);
                JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] WriteAtomic: failed to clear destination '{userPath}': {clearErr} (tmp cleaned)");
                return clearErr;
            }
        }

        var renameErr = AtomicFileHelper.RenameWithRetry(tmpPath, userPath);
        if (renameErr != Error.Ok)
        {
            // Preserve tmp: the destination is already gone, so the tmp is the only durable
            // copy of the new content. ReadIfExists's recovery branch promotes it on next load.
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] WriteAtomic: rename '{tmpPath}' -> '{userPath}' failed after {AtomicFileHelper.RenameRetryCount} retries: {renameErr}; tmp preserved for ReadIfExists recovery");
            return renameErr;
        }

        return Error.Ok;
    }

    /// <summary>
    /// True when <see cref="ReadIfExists{T}"/> has something to read at <paramref name="userPath"/>: the file, or
    /// the temp copy an interrupted <see cref="WriteAtomic{T}"/> left behind.
    /// </summary>
    public static bool Exists(string userPath)
        => FileAccess.FileExists(userPath) || FileAccess.FileExists(AtomicFileHelper.MakeTempPath(userPath));

    /// <summary>
    /// Loads the resource at <paramref name="userPath"/>, or null when absent, unloadable or not a
    /// <typeparamref name="T"/>. The default <see cref="ResourceLoader.CacheMode.Ignore"/> reads the disk and gives
    /// each call its own instance. <see cref="ResourceLoader.CacheMode.Reuse"/> can return an instance older than the
    /// file, and <see cref="ResourceLoader.CacheMode.Replace"/> overwrites instances earlier calls returned.
    /// </summary>
    public static T? ReadIfExists<T>(
        string userPath,
        ResourceLoader.CacheMode cache = ResourceLoader.CacheMode.Ignore) where T : Resource
    {
        var recovery = AtomicFileHelper.RecoverTemp(userPath);
        if (recovery is { } recoveryErr)
        {
            if (recoveryErr != Error.Ok)
            {
                JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] ReadIfExists: recovery rename to '{userPath}' failed: {recoveryErr}; tmp left in place");
                return null;
            }

            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] ReadIfExists: recovered an interrupted write of '{userPath}'");
        }

        if (!FileAccess.FileExists(userPath))
        {
            return null;
        }

        var loaded = ResourceLoader.Load(userPath, string.Empty, cache);
        if (loaded is T typed)
        {
            return typed;
        }

        JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] ReadIfExists: type mismatch at '{userPath}': expected {typeof(T).Name}, got {loaded?.GetType().Name ?? "<null>"}");
        loaded?.Dispose();
        return null;
    }

    /// <summary>
    /// Removes the file, its temp copy and its backup, so a deleted artifact cannot come back on the next load.
    /// Files set aside stay. Returns the first error; <see cref="Error.Ok"/> when nothing exists.
    /// </summary>
    public static Error DeleteIfExists(string userPath)
    {
        // The file goes last: a crash between removals must not leave only a copy that a load would promote.
        var err = RemoveIfPresent(AtomicFileHelper.MakeTempPath(userPath));
        if (err == Error.Ok)
        {
            err = RemoveIfPresent(AtomicFileHelper.MakeBackupPath(userPath));
        }

        return err != Error.Ok ? err : RemoveIfPresent(userPath);
    }

    /// <summary>
    /// Sets a file the caller rejected aside under <see cref="AtomicFileHelper.MakeQuarantinePath"/>, replacing an
    /// older quarantined file, so it stays available for inspection. No-op when <paramref name="userPath"/> is absent.
    /// A temp copy is left in place: it is the newer content of an interrupted write.
    /// </summary>
    public static Error Quarantine(string userPath)
    {
        if (!FileAccess.FileExists(userPath))
        {
            return Error.Ok;
        }

        var quarantinePath = AtomicFileHelper.MakeQuarantinePath(userPath);
        var err = RemoveIfPresent(quarantinePath);
        if (err == Error.Ok)
        {
            err = AtomicFileHelper.RenameWithRetry(userPath, quarantinePath);
        }

        if (err == Error.Ok)
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] Quarantine: moved '{userPath}' to '{quarantinePath}'");
        }
        else
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] Quarantine: failed to move '{userPath}' to '{quarantinePath}': {err}");
        }

        return err;
    }

    private static Error MoveToBackup(string userPath)
    {
        var backupPath = AtomicFileHelper.MakeBackupPath(userPath);
        var err = RemoveIfPresent(backupPath);
        return err != Error.Ok ? err : AtomicFileHelper.RenameWithRetry(userPath, backupPath);
    }

    private static Error RemoveIfPresent(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            return Error.Ok;
        }

        var err = DirAccess.RemoveAbsolute(path);
        if (err != Error.Ok)
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] failed to remove '{path}': {err}");
        }

        return err;
    }
}
