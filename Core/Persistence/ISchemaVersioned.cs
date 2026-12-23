namespace Jmodot.Core.Persistence;

/// <summary>A persisted payload that states the schema version it was written at.</summary>
public interface ISchemaVersioned
{
    /// <summary>
    /// Set by the save helper (<c>VersionedResourceFile</c>) when it migrates a payload it read and when it writes one.
    /// Other code does not need to set it.
    /// </summary>
    int SchemaVersion { get; set; }
}
