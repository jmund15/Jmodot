namespace Jmodot.Implementation.Persistence;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Godot;
using Jmodot.Core.Persistence;
using Jmodot.Implementation.Shared;

/// <summary>
/// The one read and write path of a versioned <c>.tres</c> save. A file is usable when it opens, loads as
/// <typeparamref name="T"/> through <see cref="AtomicResourceFile.ReadIfExists{T}"/>, is not from a newer schema
/// version and its migrations run.
/// </summary>
/// <remarks>
/// <para>
/// A save type keeps one instance for its file for the whole session, because the instance remembers which files a
/// load rejected. A write never overwrites, deletes or turns into the backup a file that a load rejected, whatever the
/// file holds by then: it first sets the file aside under <c>.corrupt</c>, under <c>.unopened</c> when it never
/// opened, or under <c>.v&lt;n&gt;</c> when a newer schema version <c>n</c> wrote it. While the main file cannot be
/// set aside, <see cref="Write"/> writes nothing and returns the error.
/// </para>
/// <para>
/// A <c>durable</c> save keeps its previous version as <see cref="AtomicFileHelper.MakeBackupPath"/>, and a load that
/// cannot use the main file takes that backup. A backup that cannot be replaced stays as it is and does not stop a
/// write. An earlier set-aside file is never replaced.
/// </para>
/// <para>
/// Failed writes and loads that cost the player something go to <see cref="SaveHealth"/>. A load with no file at all,
/// or of the temp copy of an interrupted write, costs nothing.
/// </para>
/// <para>
/// A save that is not durable keeps no backup and one set-aside file per marker. A load leaves a file that a later
/// load may still read (it never opened, or a newer build wrote it) in place until the next write.
/// </para>
/// </remarks>
/// <typeparam name="T">The payload resource.</typeparam>
public sealed class VersionedResourceFile<T> where T : Resource, ISchemaVersioned
{
    private static readonly Regex SchemaVersionLine = new(@"^SchemaVersion = (-?\d+)\r?$", RegexOptions.Multiline);

    private readonly string _logTag;
    private readonly string _backupPath;
    private readonly int _currentVersion;
    private readonly IReadOnlyDictionary<int, Action<T>> _migrations;
    private readonly bool _durable;

    // Path of each rejected file that is still in place, with the marker to set it aside under. Only setting the file
    // aside clears an entry: a later read that succeeds does not mean the session's data came from that file.
    private readonly Dictionary<string, string> _rejected = new();

    /// <param name="logTag">Names the owning save in warnings.</param>
    /// <param name="path">The save's main file, under <c>user://</c>.</param>
    /// <param name="currentVersion">The schema version this build writes, and the newest it reads.</param>
    /// <param name="migrations">Keyed by source version, as <see cref="SchemaMigrator"/> reads them.</param>
    /// <param name="durable">True for progress the player must not lose; see the class remarks.</param>
    public VersionedResourceFile(
        string logTag,
        string path,
        int currentVersion,
        IReadOnlyDictionary<int, Action<T>> migrations,
        bool durable)
    {
        this._logTag = logTag;
        this.Path = path;
        this._backupPath = AtomicFileHelper.MakeBackupPath(path);
        this._currentVersion = currentVersion;
        this._migrations = migrations;
        this._durable = durable;
    }

    /// <summary>The save's main file.</summary>
    public string Path { get; }

    /// <summary>True when <see cref="TryLoad"/> has a file to read.</summary>
    public bool Exists
        => AtomicResourceFile.Exists(this.Path) || (this._durable && AtomicFileHelper.Exists(this._backupPath));

    /// <summary>
    /// True after a <see cref="Write"/> that failed, until one succeeds or <see cref="Delete"/> is called: the caller
    /// holds content that is on no disk yet.
    /// </summary>
    public bool HasFailedWrite { get; private set; }

    /// <summary>
    /// Reads and migrates the save. False, with <paramref name="data"/> null, when no copy of it is usable. Moves
    /// files on disk as the class remarks describe.
    /// </summary>
    public bool TryLoad([NotNullWhen(true)] out T? data)
    {
        var found = false;
        // Setting a rejected main file aside can uncover the temp copy of an interrupted write, which is read next.
        while (AtomicResourceFile.Exists(this.Path))
        {
            found = true;
            data = this.ReadUsable(this.Path, out var marker, AtomicFileHelper.LoadRetryCount);
            if (data != null)
            {
                return true;
            }

            this._rejected[this.Path] = marker;
            var laterLoadMayRead = !this._durable && marker != AtomicFileHelper.CorruptMarker;
            if (laterLoadMayRead || this.SetRejectedAside(this.Path) != Error.Ok)
            {
                break;
            }
        }

        data = null;
        if (this._durable && AtomicFileHelper.Exists(this._backupPath))
        {
            found = true;
            if (this.TryRestoreBackup(out data))
            {
                SaveHealth.ReportLoad(SaveTrouble.OlderCopyLoaded);
                return true;
            }
        }

        if (found)
        {
            SaveHealth.ReportLoad(SaveTrouble.NothingLoaded);
        }

        return false;
    }

    /// <summary>
    /// Stamps the current schema version on <paramref name="data"/> and writes it. Returns an error and writes nothing
    /// while a main file it must not overwrite cannot be set aside.
    /// </summary>
    public Error Write(T data)
    {
        var err = this.WriteUnlessBlocked(data);
        this.HasFailedWrite = err != Error.Ok;
        SaveHealth.ReportWrite(this.Path, err);
        return err;
    }

    /// <summary>
    /// Removes every copy <see cref="TryLoad"/> could read, and returns the first error. Files set aside stay.
    /// </summary>
    public Error Delete()
    {
        this.HasFailedWrite = false;
        SaveHealth.Forget(this.Path);
        return AtomicResourceFile.DeleteIfExists(this.Path);
    }

    private Error WriteUnlessBlocked(T data)
    {
        var err = this._durable ? this.SetAsideUnlessUsable(this.Path) : this.SetRejectedAside(this.Path);
        if (err != Error.Ok)
        {
            return err;
        }

        data.SchemaVersion = this._currentVersion;
        var keepBackup = this._durable && this.SetAsideUnlessUsable(this._backupPath) == Error.Ok;
        return AtomicResourceFile.WriteAtomic(data, this.Path, keepBackup);
    }

    private bool TryRestoreBackup([NotNullWhen(true)] out T? data)
    {
        data = this.ReadUsable(this._backupPath, out var marker, AtomicFileHelper.LoadRetryCount);
        if (data == null)
        {
            this._rejected[this._backupPath] = marker;
            this.SetRejectedAside(this._backupPath);
            return false;
        }

        // A main file or temp copy still here could not be set aside, and the backup stays where it is.
        var err = AtomicResourceFile.Exists(this.Path)
            ? Error.AlreadyExists
            : AtomicFileHelper.RenameWithRetry(this._backupPath, this.Path);
        this.Warn(err == Error.Ok
            ? $"'{this.Path}' was missing or unusable; restored the last good save from '{this._backupPath}'."
            : $"'{this.Path}' was missing or unusable; loaded '{this._backupPath}' but could not restore it: {err}");
        return true;
    }

    /// <summary>The migrated content of a usable file; otherwise null, with the marker to set the file aside under.</summary>
    private T? ReadUsable(string path, out string marker, int openAttempts = AtomicFileHelper.RenameRetryCount)
    {
        // The temp copy of an interrupted write takes its place first, so that it gets the same wait and marker.
        var recovery = AtomicFileHelper.RecoverTemp(path, openAttempts);
        if (recovery == Error.Ok)
        {
            this.Warn($"Recovered an interrupted write of '{path}'.");
        }

        var opened = recovery is null or Error.Ok
            ? AtomicFileHelper.CheckReadable(path, openAttempts)
            : recovery.Value;
        if (opened is not (Error.Ok or Error.FileNotFound))
        {
            this.Warn($"Could not open '{path}': {opened}");
            marker = AtomicFileHelper.UnopenedMarker;
            return null;
        }

        T? stored = null;
        try
        {
            stored = AtomicResourceFile.ReadIfExists<T>(path);
        }
        catch (Exception ex)
        {
            // The file is user-editable and ReadIfExists does not guard ResourceLoader.Load.
            this.Warn($"Load failed reading '{path}': {ex}");
        }

        var version = stored?.SchemaVersion ?? ReadVersionFromText(path);
        if (version > this._currentVersion)
        {
            this.Warn($"On-disk schema version {version} is newer than supported {this._currentVersion} for '{path}'; not loading it.");
            marker = $".v{version}";
            return null;
        }

        marker = AtomicFileHelper.CorruptMarker;
        return stored != null && this.TryMigrate(stored, path) ? stored : null;
    }

    private bool TryMigrate(T stored, string path)
    {
        try
        {
            stored.SchemaVersion = SchemaMigrator.MigrateIfNeeded(stored, stored.SchemaVersion, this._currentVersion, this._migrations);
            return true;
        }
        catch (Exception ex)
        {
            this.Warn($"Migration failed for '{path}': {ex}");
            return false;
        }
    }

    /// <summary>Clears <paramref name="path"/> for a write that replaces it: a usable file stays, any other is set aside.</summary>
    private Error SetAsideUnlessUsable(string path)
    {
        if (!this._rejected.ContainsKey(path)
            && AtomicResourceFile.Exists(path)
            && this.ReadUsable(path, out var marker) == null)
        {
            this._rejected[path] = marker;
        }

        return this.SetRejectedAside(path);
    }

    private Error SetRejectedAside(string path)
    {
        if (!this._rejected.TryGetValue(path, out var marker))
        {
            return Error.Ok;
        }

        var err = AtomicFileHelper.SetAside(path, marker, this._logTag, replaceEarlier: !this._durable);
        if (err == Error.Ok)
        {
            this._rejected.Remove(path);
        }

        return err;
    }

    private void Warn(string message) => JmoLogger.Warning(this._logTag, $"[{this._logTag}] {message}");

    // A newer build's file can name a script this build lacks, which fails the whole load, so the version is
    // then read from the file's text. 0 when the text states none.
    private static int ReadVersionFromText(string path)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null)
        {
            return 0;
        }

        var match = SchemaVersionLine.Match(file.GetAsText());
        return match.Success && int.TryParse(match.Groups[1].Value, out var version) ? version : 0;
    }
}
