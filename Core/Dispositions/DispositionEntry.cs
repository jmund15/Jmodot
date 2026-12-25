namespace Jmodot.Core.Dispositions;

using Godot;
using Jmodot.Core.Identification;
using Jmodot.Core.Shared.Attributes;

/// <summary>
///     One directional row in a <see cref="DispositionTable" />: "when an <see cref="Observer" /> (or any
///     descendant) regards a <see cref="Target" /> (or any descendant), apply <see cref="Rule" />". The most
///     specific match wins; <see cref="Priority" /> breaks ties between equally specific rows.
/// </summary>
[GlobalClass, Tool]
public partial class DispositionEntry : Resource
{
    /// <summary>The side whose attitude this entry sets.</summary>
    [Export, RequiredExport] public Category Observer { get; private set; } = null!;
    /// <summary>The side that attitude is aimed at.</summary>
    [Export, RequiredExport] public Category Target { get; private set; } = null!;
    /// <summary>How the first side feels about the second.</summary>
    [Export, RequiredExport] public DispositionRule Rule { get; private set; } = null!;
    /// <summary>Breaks a tie between two entries that match equally closely. The higher number wins.</summary>
    [Export] public int Priority { get; private set; } = 0;

    #region Test Helpers
#if TOOLS
    internal void SetObserver(Category value) => Observer = value;
    internal void SetTarget(Category value) => Target = value;
    internal void SetRule(DispositionRule value) => Rule = value;
    internal void SetPriority(int value) => Priority = value;
#endif
    #endregion
}
