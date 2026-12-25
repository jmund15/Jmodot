namespace Jmodot.Core.Dispositions;

using Godot;
using Godot.Collections;

/// <summary>
///     Designer-authored set of directional <see cref="DispositionEntry" /> rows, read by a
///     <see cref="DispositionResolver" />.
/// </summary>
[GlobalClass, Tool]
public partial class DispositionTable : Resource
{
    /// <summary>Who feels how about whom. The closest matching entry wins.</summary>
    [Export] public Array<DispositionEntry> Entries { get; private set; } = new();

    #region Test Helpers
#if TOOLS
    internal void SetEntries(Array<DispositionEntry> value) => Entries = value;
#endif
    #endregion
}
