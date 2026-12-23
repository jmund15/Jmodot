namespace Jmodot.Implementation.Persistence;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Godot;
using Jmodot.Core.Persistence;
using Jmodot.Implementation.Shared;

/// <summary>
/// The one read and write path of a versioned <c>.tres</c> save. A file is usable when it loads as
/// <typeparamref name="T"/>, its schema version is from 0 to the current one and its migrations run.
/// </summary>
/// <remarks>
/// <para>
/// A <c>durable</c> save keeps its previous version as <see cref="AtomicFileHelper.MakeBackupPath"/>. It never
/// overwrites a file it cannot use: the file is first set aside under <c>.corrupt</c>, or under <c>.v&lt;n&gt;</c>
/// when a newer schema version <c>n</c> wrote it, and an earlier set-aside file is never replaced. A load that
/// cannot use the main file takes the backup and makes it the main file.
/// </para>
/// <para>
/// A save that is not durable keeps no backup. It quarantines an unusable file when it is loaded
/// (<see cref="AtomicResourceFile.Quarantine"/>) and leaves a newer file in place.
/// </para>
/// </remarks>
/// <typeparam name="T">The payload resource.</typeparam>
public sealed class VersionedResourceFile<T> where T : Resource, ISchemaVersioned
{
    private static readonly Regex SchemaVersionLine = new(@"^SchemaVersion = (-?\d+)\r?$", RegexOptions.Multiline);

    private readonly string _logTag;
    private readonly int _currentVersion;
    private readonly IReadOnlyDictionary<int, Action<T>> _migrations;
    private readonly bool _durable;

    /// <param name="logTag">Names the owning save in warnings.</param>
    /// <param name="currentVersion">The newest schema version this build reads.</param>
    /// <param name="migrations">Keyed by source version, as <see cref="SchemaMigrator"/> reads them.</param>
    /// <param name="durable">True for progress the player must not lose; see the class remarks.</param>
    public VersionedResourceFile(
        string logTag,
        int currentVersion,
        IReadOnlyDictionary<int, Action<T>> migrations,
        bool durable)
    {
        this._logTag = logTag;
        this._currentVersion = currentVersion;
        this._migrations = migrations;
        this._durable = durable;
    }

    /// <summary>True when <see cref="TryLoad"/> has a file to read.</summary>
    public bool Exists(string userPath)
        => AtomicResourceFile.Exists(userPath)
            || (this._durable && FileAccess.FileExists(AtomicFileHelper.MakeBackupPath(userPath)));

    /// <summary>
    /// Reads and migrates the save. False, with <paramref name="data"/> null, when no copy of it is usable. Moves
    /// files on disk as the class remarks describe.
    /// </summary>
    public bool TryLoad(string userPath, [NotNullWhen(true)] out T? data)
    {
        data = null;
        if (!this.Exists(userPath))
        {
            return false;
        }

        if (AtomicResourceFile.Exists(userPath))
        {
            var (stored, version) = this.Read(userPath);
            if (this.IsUsable(stored, version) && this.TryMigrate(stored, userPath))
            {
                data = stored;
                return true;
            }

            if (!this._durable)
            {
                if (version > this._currentVersion)
                {
                    this.Warn($"On-disk schema version {version} is newer than supported {this._currentVersion} for '{userPath}'; not loading it.");
                    return false;
                }

                this.Warn($"'{userPath}' is not a usable save.");
                AtomicResourceFile.Quarantine(userPath);
                return false;
            }

            this.SetAside(userPath, version);
        }

        return this._durable && this.TryRestoreBackup(userPath, out data);
    }

    /// <summary>
    /// Writes <paramref name="data"/> as it stands, stamping no version. A durable save returns an error and writes
    /// nothing when a file it cannot use cannot be set aside.
    /// </summary>
    public Error Write(T data, string userPath)
    {
        if (this._durable)
        {
            foreach (var copy in new[] { userPath, AtomicFileHelper.MakeBackupPath(userPath) })
            {
                var err = this.SetAsideIfUnusable(copy);
                if (err != Error.Ok)
                {
                    return err;
                }
            }
        }

        return AtomicResourceFile.WriteAtomic(data, userPath, keepBackup: this._durable);
    }

    private bool TryRestoreBackup(string userPath, [NotNullWhen(true)] out T? data)
    {
        data = null;
        var backupPath = AtomicFileHelper.MakeBackupPath(userPath);
        if (!FileAccess.FileExists(backupPath))
        {
            return false;
        }

        var (stored, version) = this.Read(backupPath);
        if (!this.IsUsable(stored, version) || !this.TryMigrate(stored, backupPath))
        {
            this.SetAside(backupPath, version);
            return false;
        }

        data = stored;
        // A main file still here could not be set aside, and the backup stays where it is.
        var err = FileAccess.FileExists(userPath)
            ? Error.AlreadyExists
            : AtomicFileHelper.RenameWithRetry(backupPath, userPath);
        this.Warn(err == Error.Ok
            ? $"'{userPath}' was missing or unusable; restored the last good save from '{backupPath}'."
            : $"'{userPath}' was missing or unusable; loaded '{backupPath}' but could not restore it: {err}");
        return true;
    }

    private (T? Stored, int Version) Read(string path)
    {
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

        return (stored, stored?.SchemaVersion ?? ReadVersionFromText(path));
    }

    private bool IsUsable([NotNullWhen(true)] T? stored, int version)
        => stored != null && version >= 0 && version <= this._currentVersion;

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

    private Error SetAsideIfUnusable(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            return Error.Ok;
        }

        var (stored, version) = this.Read(path);
        return this.IsUsable(stored, version) ? Error.Ok : this.SetAside(path, version);
    }

    private Error SetAside(string path, int version)
    {
        if (!FileAccess.FileExists(path))
        {
            return Error.Ok;
        }

        var marker = version > this._currentVersion ? $".v{version}" : ".corrupt";
        var asidePath = AtomicFileHelper.MakeSetAsidePath(path, marker);
        var err = AtomicFileHelper.RenameWithRetry(path, asidePath);
        this.Warn(err == Error.Ok
            ? $"This build cannot use '{path}'; set it aside as '{asidePath}'."
            : $"This build cannot use '{path}' and could not set it aside as '{asidePath}': {err}");
        return err;
    }

    private void Warn(string message) => JmoLogger.Warning(this._logTag, $"[{this._logTag}] {message}");

    // A newer build's file can name a script this build lacks, which fails the whole load, so the version is
    // then read from the file's text. 0 when the text states none.
    private static int ReadVersionFromText(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            return 0;
        }

        var match = SchemaVersionLine.Match(FileAccess.GetFileAsString(path));
        return match.Success && int.TryParse(match.Groups[1].Value, out var version) ? version : 0;
    }
}
