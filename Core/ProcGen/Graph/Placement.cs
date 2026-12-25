namespace Jmodot.Core.ProcGen.Graph;

/// <summary>A room under judgment: what it would be, where it would join and what for.</summary>
/// <param name="Slot">
///     The open door it would join. Null for the floor's first room, where a rule about neighbours says yes and a rule
///     about the room itself still counts.
/// </param>
/// <param name="Entry">The door it would be entered by; null with <paramref name="Slot" />.</param>
/// <param name="Template">The room.</param>
/// <param name="Part">Which pass draws it.</param>
public readonly record struct Placement(CandidateSlot? Slot, IGraphPort? Entry, INodeTemplate Template, EdgeProvenanceKind Part)
{
    /// <summary>
    ///     The second door the room closes on as it joins, which only a loop's last room has; null otherwise. Such a room
    ///     is judged once beside each door, with the other one here: a rule about neighbours reads <see cref="Slot" />, and
    ///     a rule about the room itself, such as its depth, reads both and answers the same either way round.
    /// </summary>
    public CandidateSlot? OtherSlot { get; init; }
}
