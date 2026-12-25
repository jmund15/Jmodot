namespace Jmodot.Core.Visual.Effects;

using Godot;

/// <summary>
/// Where effects that outlive their maker go. A level that has no clean-up of its own names a parent, and what
/// is put there ends with the level.
/// </summary>
public static class WorldEffects
{
    /// <summary>The level's parent for world effects. Null, freed or out of the tree means the tree root.</summary>
    public static Node? Parent { get; set; }

    /// <summary>
    /// The parent for an effect made by <paramref name="near"/>, which must be inside the tree. Place the effect
    /// before it enters the tree, through <see cref="Jmodot.Implementation.Shared.SpawnRootPlacement.PlaceAndAdd"/>.
    /// </summary>
    public static Node ParentFor(Node near)
        => GodotObject.IsInstanceValid(Parent) && Parent!.IsInsideTree() ? Parent : near.GetTree().Root;

    internal static void Reset() => Parent = null;
}
