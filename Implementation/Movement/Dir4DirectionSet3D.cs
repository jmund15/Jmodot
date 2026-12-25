namespace Jmodot.Implementation.Movement;

using Core.Movement;

/// <summary>
///     DirectionSet3D specifically for 4 cardinal directions on the XZ plane.
/// </summary>
[GlobalClass, Tool]
public sealed partial class Dir4DirectionSet3D : DirectionSet3D
{
    public Dir4DirectionSet3D()
    {
        this.Directions = new[]
        {
            new Vector3(1, 0, 0), // Right
            new Vector3(0, 0, 1), // Back (+Z)
            new Vector3(-1, 0, 0), // Left
            new Vector3(0, 0, -1), // Forward (-Z)
        };
    }
}
