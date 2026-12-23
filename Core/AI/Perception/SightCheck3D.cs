namespace Jmodot.Core.AI.Perception;

using Godot;
using Stats;

/// <summary>One sight question put to <see cref="PerceptionDefaults.SightReach3D"/>.</summary>
/// <param name="Observer">The sensor node, in the tree.</param>
/// <param name="Target">The candidate body, in the tree.</param>
/// <param name="ObserverStats">The observer's stats, or null when it has none.</param>
/// <param name="Range">The sensor's full sight range in metres, above 0.</param>
public readonly record struct SightCheck3D(Node3D Observer, Node3D Target, IStatProvider? ObserverStats, float Range);
