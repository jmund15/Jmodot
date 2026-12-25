namespace Jmodot.Implementation.Shared;

using System;
using Godot;

/// <summary>One delay from <see cref="GameClock.After"/>. It ends when it fires, is cancelled, or its owner leaves play.</summary>
public sealed class DelayHandle
{
    private readonly Node _owner;
    private readonly Action _stopWatch;
    private Action? _action;

    internal DelayHandle(Node owner, Action action)
    {
        _owner = owner;
        _action = action;
        _stopWatch = owner.OnLeftPlay(Cancel);
    }

    /// <summary>True until the delay fires or ends without firing.</summary>
    public bool IsPending => _action != null;

    /// <summary>Ends the delay without running its action. Safe to call at any time.</summary>
    public void Cancel()
    {
        if (_action == null) { return; }
        _action = null;
        _stopWatch();
    }

    internal void Fire()
    {
        var action = _action;
        Cancel();
        // Asked again here: a free or a removal in this same step is only known to the watch on the next idle step.
        if (action == null || !GodotObject.IsInstanceValid(_owner) || !_owner.IsInsideTree() || _owner.IsQueuedForDeletion())
        {
            return;
        }
        action();
    }
}
