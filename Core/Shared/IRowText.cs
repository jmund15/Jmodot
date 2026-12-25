namespace Jmodot.Core.Shared;

/// <summary>
/// A <see cref="Resource"/> that can say what it is set up to do, such as "Range 0 to 3 m". An Inspector
/// row, a setup warning and a log line show these words when the author gave the Resource no name.
/// </summary>
/// <remarks>
/// The words are derived on each read and never stored, so they cannot go stale and never reach a file.
/// They are read in the editor on half-filled Resources: an implementer handles empty slots, never throws,
/// and reads nothing that needs a running game.
/// </remarks>
public interface IRowText
{
    /// <summary>A few plain words, with no type name and no final full stop.</summary>
    string RowText { get; }
}
