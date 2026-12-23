namespace Jmodot.Core.Combat.Status;

/// <summary>
/// A status that a <c>HoldWhileActive</c> interaction can pause. Holding stops the status from
/// progressing (ticks, duration) without ending it; releasing resumes it where it stopped.
/// </summary>
public interface IHoldable
{
    /// <summary>True while a holding status is active.</summary>
    bool IsHeld { get; }

    /// <summary>Pauses (<paramref name="held"/> true) or resumes this status.</summary>
    void SetHeld(bool held);
}
