namespace Jmodot.Core.Visual.Effects;

using Godot;

/// <summary>
/// An exempt node that fades with its host anyway. An actor-wide fade cannot write its subtree, so it asks the owner
/// for a tweener on the owner's own channel.
/// </summary>
public interface IHostFadeParticipant : IVisualEffectExempt
{
    /// <summary>
    /// Adds to <paramref name="tween"/> the tweener that takes this node's host-fade factor to
    /// <paramref name="targetAlpha"/> over <paramref name="duration"/> seconds, multiplied over whatever it draws, and
    /// returns it for the caller to set its ease and transition.
    /// </summary>
    PropertyTweener AddHostFadeTweener(Tween tween, float targetAlpha, float duration);
}
