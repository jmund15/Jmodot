namespace Jmodot.Core.Visual.Effects;

/// <summary>
/// Marks a node whose whole subtree visual effects must not touch: a node that implements it owns the
/// colour and material of everything below it. <see cref="VisualNodeAggregator.CollectSprites(Godot.Node)"/>
/// stops at it, so effect controllers, material binders and tints that walk an actor's sprites skip it, and art
/// measurement leaves it out. An owner that should still fade with its host also implements
/// <see cref="IHostFadeParticipant"/>.
/// </summary>
public interface IVisualEffectExempt
{
}
