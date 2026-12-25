namespace Jmodot.Core.AI.HSM;

/// <summary>
/// A move one state makes: where it goes and what must be true. Use it for a move only this state makes; put what
/// may interrupt many states on the state it leads to, as a <see cref="StateEntryRule"/>.
/// </summary>
/// <remarks>
/// With no conditions the move never happens by itself.
/// </remarks>
[GlobalClass, Tool]
public partial class StateTransition : MoveRule
{
    /// <summary>The state to go to, as a path from the state that holds this transition.</summary>
    [Export(PropertyHint.NodePathValidTypes, "State")]
    public NodePath? TargetStatePath { get; private set; }

    /// <summary>Hand the move up when the target is not a sibling, so a compound further out can make it.</summary>
    [Export] public bool CanPropagateUp { get; private set; } = false;

    /// <summary>Move even when this state asks to finish first (its minimum time or its clip). Off by default.</summary>
    [Export] public override bool Urgent { get; protected set; } = false;

    #region Test Helpers
#if TOOLS
    internal void _TestSetTargetStatePath(NodePath path) => TargetStatePath = path;
#endif
    #endregion
}
