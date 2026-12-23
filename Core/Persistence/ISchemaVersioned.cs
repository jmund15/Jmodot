namespace Jmodot.Core.Persistence;

/// <summary>A persisted payload that states the schema version it was written at.</summary>
public interface ISchemaVersioned
{
    /// <summary>Set by the owning repository when it migrates the payload.</summary>
    int SchemaVersion { get; set; }
}
