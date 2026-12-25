namespace Jmodot.Implementation.Persistence;

using System;
using System.IO;
using System.Text;
using System.Threading;
using Godot;
using Jmodot.Implementation.Shared;
using FileAccess = Godot.FileAccess;

/// <summary>
/// Shared low-level atomic-file primitives used by <see cref="AtomicResourceFile"/> and
/// <see cref="AtomicConfigFile"/>. They log nothing, so the calling
/// public methods warn under their own <c>LogTag</c>; <see cref="SetAside"/> warns under the tag it is given.
/// <para>
/// Memory rules pinned here: <c>arch_rule_atomic_rename_tmp_is_durable.md</c> (the rename
/// IS the commit; on failure tmp IS the new state) and
/// <c>gotcha_godot_resourcesaver_extension_dispatch.md</c> (insert <c>.tmp</c> BEFORE the
/// final extension, not after — <see cref="MakeTempPath"/>).
/// </para>
/// </summary>
public static class AtomicFileHelper
{
    public const int RenameRetryCount = 3;
    public const int RenameRetryDelayMs = 50;

    /// <summary>
    /// Attempts a load makes to open a file that another program holds: about one second. A load runs at boot, where
    /// a short wait costs the player less than going on from an older save.
    /// </summary>
    public const int LoadRetryCount = 20;

    /// <summary>Set-aside marker of a file that opened and holds nothing the build can use.</summary>
    public const string CorruptMarker = ".corrupt";

    /// <summary>Set-aside marker of a file that never opened, so what it holds may be good.</summary>
    public const string UnopenedMarker = ".unopened";

    /// <summary>
    /// Compose a temp-path companion for <paramref name="userPath"/> by inserting
    /// <c>.tmp</c> immediately before the final extension. Paths without an extension
    /// receive a trailing <c>.tmp</c> instead.
    /// </summary>
    public static string MakeTempPath(string userPath) => InsertBeforeExtension(userPath, ".tmp");

    /// <summary>
    /// Compose the path where an engine saver writes its own text, by inserting <c>.part</c> the way
    /// <see cref="MakeTempPath"/> inserts <c>.tmp</c>. No load reads that path, so a crash during that save leaves
    /// nothing that could pass for one.
    /// </summary>
    public static string MakePartPath(string userPath) => InsertBeforeExtension(userPath, ".part");

    /// <summary>
    /// Compose the path of the previous version a durable save keeps, by inserting <c>.bak</c> the way
    /// <see cref="MakeTempPath"/> inserts <c>.tmp</c>.
    /// </summary>
    public static string MakeBackupPath(string userPath) => InsertBeforeExtension(userPath, ".bak");

    /// <summary>
    /// True when anything is at <paramref name="path"/>, also when it cannot be opened.
    /// </summary>
    public static bool Exists(string path) => OpenError(path) != Error.FileNotFound;

    /// <summary>
    /// Whether <paramref name="path"/> can be read: <see cref="Error.Ok"/>, <see cref="Error.FileNotFound"/>, or why
    /// it cannot be opened. Retries as <see cref="RenameWithRetry"/> does, because another program can hold the file
    /// for a moment. A load passes <see cref="LoadRetryCount"/>.
    /// </summary>
    public static Error CheckReadable(string path, int attempts = RenameRetryCount) => Retry(() => OpenError(path), attempts);

    /// <summary>
    /// Moves a file the caller rejected out of the way so that a write cannot destroy it, and warns under
    /// <paramref name="logTag"/>. The new name is <paramref name="userPath"/> with <paramref name="marker"/> before
    /// the extension, numbered from 2 when that is taken; with <paramref name="replaceEarlier"/> the earlier file is
    /// replaced instead. When only the temp copy of an interrupted write is left, it is that copy that moves.
    /// Returns <see cref="Error.Ok"/> once nothing is at <paramref name="userPath"/>.
    /// </summary>
    public static Error SetAside(string userPath, string marker, string logTag, bool replaceEarlier = false)
    {
        var err = RecoverTemp(userPath) ?? Error.Ok;
        if (err == Error.Ok && !Exists(userPath))
        {
            return Error.Ok;
        }

        var asidePath = InsertBeforeExtension(userPath, marker);
        for (var n = 2; !replaceEarlier && FileAccess.FileExists(asidePath); n++)
        {
            asidePath = InsertBeforeExtension(userPath, $"{marker}.{n}");
        }

        if (err == Error.Ok)
        {
            err = RemoveWithRetry(asidePath);
        }

        if (err == Error.Ok)
        {
            err = RenameWithRetry(userPath, asidePath);
        }

        JmoLogger.Warning(logTag, err == Error.Ok
            ? $"[{logTag}] cannot use '{userPath}'; set it aside as '{asidePath}'"
            : $"[{logTag}] cannot use '{userPath}' and could not set it aside as '{asidePath}': {err}");
        return err;
    }

    /// <summary>
    /// Creates the folder <paramref name="path"/> sits in, when it is missing. A failure is left to the write that
    /// follows, which reports it.
    /// </summary>
    public static void EnsureFolder(string path) => DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());

    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/>, creating its folder first, and waits until it is on the disk, because the system
    /// can otherwise make a later rename permanent before the content, and a power cut in between damages the file that
    /// was just put in place. Retries as <see cref="RenameWithRetry"/> does.
    /// </summary>
    public static Error WriteText(string path, string text)
    {
        EnsureFolder(path);
        return Retry(() => TryWriteText(path, text));
    }

    /// <summary>
    /// Copies <paramref name="from"/> to <paramref name="to"/> and leaves <paramref name="from"/> where it is. The copy
    /// is written under <see cref="MakePartPath"/> and then renamed, so no load ever reads half of it.
    /// <paramref name="to"/> must not exist.
    /// </summary>
    public static Error CopyWhole(string from, string to)
    {
        var partPath = MakePartPath(to);
        var err = Retry(() => TryCopy(from, partPath));
        if (err == Error.Ok)
        {
            err = RenameWithRetry(partPath, to);
        }

        CleanupTemp(partPath);
        return err;
    }

    /// <summary>
    /// Finishes an interrupted write: when <paramref name="userPath"/> is missing and its temp copy exists, renames
    /// the copy into place and returns the result. Null when there is nothing to recover. A load passes
    /// <see cref="LoadRetryCount"/>, because the copy is the newest save and another program can hold it too.
    /// </summary>
    public static Error? RecoverTemp(string userPath, int attempts = RenameRetryCount)
    {
        if (Exists(userPath))
        {
            return null;
        }

        var tmpPath = MakeTempPath(userPath);
        return FileAccess.FileExists(tmpPath) ? RenameWithRetry(tmpPath, userPath, attempts) : null;
    }

    /// <summary>
    /// Rename <paramref name="from"/> to <paramref name="to"/> with bounded retries
    /// (<paramref name="attempts"/> of them, spaced by <see cref="RenameRetryDelayMs"/>).
    /// Returns the last observed <see cref="Error"/> on exhaustion. Caller is responsible
    /// for any logging or recovery on a non-OK return.
    /// </summary>
    public static Error RenameWithRetry(string from, string to, int attempts = RenameRetryCount)
        => Retry(() => DirAccess.RenameAbsolute(from, to), attempts);

    /// <summary>
    /// Removes the file at <paramref name="path"/>, retrying as <see cref="RenameWithRetry"/> does.
    /// <see cref="Error.Ok"/> when there is none.
    /// </summary>
    public static Error RemoveWithRetry(string path)
        => FileAccess.FileExists(path) ? Retry(() => DirAccess.RemoveAbsolute(path)) : Error.Ok;

    /// <summary>
    /// Remove the temp file at <paramref name="tmpPath"/> if it exists. Silently no-ops
    /// when the file is absent; does not log on failure.
    /// </summary>
    public static void CleanupTemp(string tmpPath)
    {
        if (FileAccess.FileExists(tmpPath))
        {
            DirAccess.RemoveAbsolute(tmpPath);
        }
    }

    private static Error TryWriteText(string path, string text) => TryWriteBytes(path, () => Encoding.UTF8.GetBytes(text));

    private static Error TryCopy(string from, string to)
        => TryWriteBytes(to, () => File.ReadAllBytes(ProjectSettings.GlobalizePath(from)));

    private static Error TryWriteBytes(string path, Func<byte[]> content)
    {
        try
        {
            var bytes = content();
            using var stream = File.Create(ProjectSettings.GlobalizePath(path));
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            return Error.Ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error.FileCantWrite;
        }
    }

    private static Error OpenError(string path)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file != null) { return Error.Ok; }

        // Linux says "cannot open", not "not found", for a path whose folder is a plain file.
        var error = FileAccess.GetOpenError();
        return DirAccess.DirExistsAbsolute(path.GetBaseDir()) ? error : Error.FileNotFound;
    }

    private static Error Retry(Func<Error> attempt, int attempts = RenameRetryCount)
    {
        var err = attempt();
        for (var n = 1; n < attempts && err != Error.Ok && err != Error.FileNotFound; n++)
        {
            Thread.Sleep(RenameRetryDelayMs);
            err = attempt();
        }

        return err;
    }

    private static string InsertBeforeExtension(string userPath, string marker)
    {
        var dot = userPath.LastIndexOf('.');
        return dot < 0 ? userPath + marker : userPath.Substring(0, dot) + marker + userPath.Substring(dot);
    }
}
