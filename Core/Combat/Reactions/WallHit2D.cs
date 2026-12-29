namespace Jmodot.Core.Combat.Reactions;

/// <summary>A 2D body met a wall it was not already touching.</summary>
/// <param name="Normal">Points out of the wall, at the body.</param>
/// <param name="Velocity">How fast the body was going into the move that met the wall, before the wall stopped it.</param>
/// <param name="Collider">What was met.</param>
/// <param name="ColliderLayers">The physics layers of what was met, so a wall can be told from a character.</param>
public sealed record WallHit2D(Vector2 Normal, Vector2 Velocity, Node Collider, uint ColliderLayers) : CombatResult;
