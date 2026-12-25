namespace Jmodot.Core.Dispositions;

using Godot;

/// <summary>
///     What one row of a <see cref="DispositionTable" /> answers. A subclass computes the verdict, so a
///     new kind of relationship is a new resource type and no consumer changes.
/// </summary>
[GlobalClass, Tool]
public abstract partial class DispositionRule : Resource
{
    public abstract DispositionResult Evaluate(in DispositionQuery query);
}
