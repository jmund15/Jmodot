namespace Jmodot.Implementation.Persistence;

using System;
using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
/// Atomic write / read / delete utilities for Godot <see cref="Resource"/> instances
/// persisted under <c>user://</c>.
/// </summary>
/// <remarks>
/// <para>
/// "Atomic" here means: <c>WriteAtomic</c> never leaves the target file in a partially-written state.
/// On every system the recipe is (write tmp, delete destination, rename tmp → destination), because on Windows
/// <c>DirAccess.RenameAbsolute</c> cannot replace a file. A crash between the delete and the rename leaves the
/// previous file deleted and the new content at <c>&lt;path&gt;.tmp</c>. The next <see cref="ReadIfExists{T}"/> or
/// <see cref="WriteAtomic{T}"/> recovers that interrupted state. A write that keeps a backup renames the previous file to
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

    // Comments to Godot. The first one tells a save cut short from a file that never had the last one.
    private const string FirstLine = "; This save is whole only if its last line says so.";
    private const string LastLine = "; end of save";

    /// <summary>
    /// Writes <paramref name="resource"/> as <c>.tres</c> text, through a temp copy that must read back whole and with
    /// the same content before it replaces anything. With <paramref name="keepBackup"/> the previous file
    /// replaces the backup unread, so the caller first moves aside a file that must not become one. A backup that
    /// cannot be replaced is a warning, and the write goes on without a new one.
    /// </summary>
    public static Error WriteAtomic<T>(T resource, string userPath, bool keepBackup = false) where T : Resource
    {
        // The temp copy of an interrupted write can be the only good copy, so it takes its place before this write uses its name.
        var recoveryErr = AtomicFileHelper.RecoverTemp(userPath) ?? Error.Ok;
        if (recoveryErr != Error.Ok)
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] WriteAtomic: could not finish the interrupted write of '{userPath}': {recoveryErr}; nothing written");
            return recoveryErr;
        }

        var tmpPath = AtomicFileHelper.MakeTempPath(userPath);

        // On a full disk Godot can report a file as saved and leave it empty or cut short, so the copy is read back.
        var saveErr = SaveWithFirstAndLastLine(resource, AtomicFileHelper.MakePartPath(userPath), tmpPath);
        if (saveErr == Error.Ok && !HoldsContentOf(tmpPath, resource))
        {
            saveErr = Error.FileCantWrite;
        }

        if (saveErr != Error.Ok)
        {
            AtomicFileHelper.CleanupTemp(tmpPath);
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] WriteAtomic: could not write '{tmpPath}': {saveErr}");
            return saveErr;
        }

        if (keepBackup && FileAccess.FileExists(userPath))
        {
            var backupErr = MoveToBackup(userPath);
            if (backupErr != Error.Ok)
            {
                JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] WriteAtomic: could not keep the previous '{userPath}' as its backup: {backupErr}; writing without one");
            }
        }

        var clearErr = AtomicFileHelper.RemoveWithRetry(userPath);
        if (clearErr != Error.Ok)
        {
            AtomicFileHelper.CleanupTemp(tmpPath);
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] WriteAtomic: failed to clear destination '{userPath}': {clearErr} (tmp cleaned)");
            return clearErr;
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
        => AtomicFileHelper.Exists(userPath) || FileAccess.FileExists(AtomicFileHelper.MakeTempPath(userPath));

    /// <summary>
    /// Loads the resource at <paramref name="userPath"/>, or null when absent, unloadable, cut short, not a
    /// <typeparamref name="T"/>, or still not open to reading after <see cref="AtomicFileHelper.CheckReadable"/>. The
    /// default <see cref="ResourceLoader.CacheMode.Ignore"/> reads the disk and gives each call its own instance.
    /// <see cref="ResourceLoader.CacheMode.Reuse"/> can return an instance older than the file, and
    /// <see cref="ResourceLoader.CacheMode.Replace"/> overwrites instances earlier calls returned.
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

        var readable = AtomicFileHelper.CheckReadable(userPath);
        if (readable == Error.FileNotFound)
        {
            return null;
        }

        if (readable != Error.Ok)
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] ReadIfExists: cannot open '{userPath}': {readable}");
            return null;
        }

        if (IsCutShort(userPath))
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] ReadIfExists: '{userPath}' is cut short; not loading it");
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
    /// Whether the file at <paramref name="path"/> reads back with the content of <paramref name="resource"/>. That it
    /// loads is not enough: Godot loads a <c>.tres</c> cut short in its last section, with the values after the cut
    /// at their defaults.
    /// </summary>
    internal static bool HoldsContentOf<T>(string path, T resource) where T : Resource
    {
        using var written = ReadIfExists<T>(path);
        if (written == null)
        {
            return false;
        }

        var lost = WrittenContent.FirstLost(resource, written);
        if (lost != null)
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] '{path}' does not hold the '{lost}' that was written to it");
        }

        return lost == null;
    }

    private static Error SaveWithFirstAndLastLine(Resource resource, string partPath, string tmpPath)
    {
        // The engine saver creates no folder, and it writes before any text this class writes itself.
        AtomicFileHelper.EnsureFolder(partPath);
        var err = ResourceSaver.Save(resource, partPath);
        if (err == Error.Ok)
        {
            err = AtomicFileHelper.WriteText(tmpPath, $"{FirstLine}\n{FileAccess.GetFileAsString(partPath)}{LastLine}\n");
        }

        AtomicFileHelper.CleanupTemp(partPath);
        return err;
    }

    /// <summary>
    /// Whether the end of a save that <see cref="WriteAtomic{T}"/> wrote is missing, as after a power cut. Such a file
    /// can still load, with the values after the cut at their defaults. False for a file that another writer made.
    /// </summary>
    private static bool IsCutShort(string path)
    {
        var text = FileAccess.GetFileAsString(path);
        return text.StartsWith(FirstLine, StringComparison.Ordinal)
            && !text.TrimEnd().EndsWith($"\n{LastLine}", StringComparison.Ordinal);
    }

    private static Error MoveToBackup(string userPath)
    {
        var backupPath = AtomicFileHelper.MakeBackupPath(userPath);
        var err = AtomicFileHelper.RemoveWithRetry(backupPath);
        return err != Error.Ok ? err : AtomicFileHelper.RenameWithRetry(userPath, backupPath);
    }

    private static Error RemoveIfPresent(string path)
    {
        var err = AtomicFileHelper.RemoveWithRetry(path);
        if (err != Error.Ok)
        {
            JmoLogger.Warning(LogTag, $"[Persistence:AtomicIO] failed to remove '{path}': {err}");
        }

        return err;
    }
}
