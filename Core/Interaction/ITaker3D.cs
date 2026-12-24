namespace Jmodot.Core.Interaction;

/// <summary>
/// Something on an entity that takes or uses things in the world, by a press or by itself. It answers for any thing, near
/// or far, so whoever shows the player what can be taken asks here and needs to know no kind of thing.
/// </summary>
public interface ITaker3D
{
    /// <summary>The physics layers the things it takes are on.</summary>
    uint TakeLayers { get; }

    /// <summary>
    /// How close <paramref name="thing"/>, a body or an area on <see cref="TakeLayers"/>, is to being taken. It must give
    /// the answer the taker itself acts on: <see cref="TakeReach.None"/> for anything it would refuse, however near.
    /// Asked many times a second for every thing in sight, so it changes nothing and allocates nothing.
    /// </summary>
    TakeReach ReachOf(Node3D thing);
}
