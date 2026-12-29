namespace Jmodot.Implementation.AI.HSM;

using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
/// Something that goes with a move, such as its sound or its dust. Add it as a child of the state whose move it goes
/// with: it happens each time that state raises <see cref="State.Cued"/>.
/// </summary>
[Tool]
public abstract partial class StateCue : Node
{
    /// <summary>How long after the move begins it happens. One still waiting when the state ends is dropped.</summary>
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float Delay { get; private set; }

    /// <summary>The state this goes with: its parent.</summary>
    protected State State { get; private set; } = null!;

    /// <summary>The body the state moves; null when that is no 2D node.</summary>
    protected Node2D? Body => State.Agent as Node2D;

    /// <summary>Whether it has happened since the state last raised its cue.</summary>
    protected bool HasActed { get; private set; }

    /// <summary>How long after the cue it first happens.</summary>
    protected virtual float FirstSeconds => Delay;

    /// <summary>How long until it happens again while the state stays; null when once is all.</summary>
    protected virtual float? RepeatSeconds => null;

    private float? _left;

    public override void _Ready()
    {
        SetPhysicsProcess(false);
        if (Engine.IsEditorHint()) { return; }
        this.ValidateRequiredExports();
        if (GetParent() is not State state)
        {
            JmoLogger.Error(this, "A state cue goes under the state it goes with.");
            return;
        }

        State = state;
        // After the body has moved and turned, so the cue happens where it now is and faces the way it now does.
        PhysicsOrder.ApplyIfDefault(this, PhysicsOrder.Facing2D + 1);
        this.BindWhileInTree<State, Action>(state, OnCued,
            static (cued, handler) => cued.Cued += handler, static (cued, handler) => cued.Cued -= handler);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Engine.IsEditorHint() || _left is not { } left) { return; }

        // A cue with no wait happens even when the state is left on the tick that raised it. Anything later needs the
        // state still there.
        if (!State.IsActive && (HasActed || left > 0f))
        {
            Stop();
            return;
        }

        left -= (float)delta;
        if (left > (float)delta / 2f)
        {
            _left = left;
            return;
        }

        Act();
        HasActed = true;
        // Carried over, so a beat keeps its time over many turns.
        if (State.IsActive && RepeatSeconds is { } again) { _left = left + again; }
        else { Stop(); }
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>(ConfigWarnings.SetupFaults(this));
        if (!ConfigWarnings.IsPartOpenedAlone(this) && (GetParent() is not { } parent || !ConfigWarnings.RunsScript<State>(parent)))
        {
            warnings.Add("Put it under the State whose move it goes with.");
        }

        return warnings.ToArray();
    }

    /// <summary>Does what this cue is for.</summary>
    protected abstract void Act();

    private void OnCued()
    {
        _left = FirstSeconds;
        HasActed = false;
        SetPhysicsProcess(true);
    }

    private void Stop()
    {
        _left = null;
        SetPhysicsProcess(false);
    }
}
