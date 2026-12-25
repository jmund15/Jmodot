namespace Jmodot.Core.Visual.Effects;

using System;
using Godot;
using Jmodot.Core.Visual.Animation.Sprite;
using Jmodot.Core.Visual.DestroyStrategies;
using Jmodot.Implementation.Shared;

/// <summary>
/// Reusable base class for one-shot animated effects (flash bangs, smoke clouds, dust, etc.).
/// Discovers an IAnimComponent child, plays an animation (specific or random variant),
/// fires EffectFinished on completion, and self-destructs via QueueFree.
/// </summary>
[GlobalClass]
public partial class OneShotAnimEffect : Node3D, IVfxNode
{
    /// <summary>
    /// Fired exactly once when the effect's lifecycle has completed — after
    /// <see cref="OnFinishDestroyStrategy"/> has run, or immediately on the fallback path.
    /// </summary>
    public event Action EffectFinished = delegate { };

    /// <summary>
    /// When true (default), automatically handles cleanup after the animation finishes.
    /// Set to false when external code manages the node's lifetime (e.g., manual fade tweens).
    /// </summary>
    [Export]
    public bool AutoFree { get; set; } = true;

    /// <summary>
    /// Optional destroy strategy to use instead of QueueFree when the effect finishes.
    /// When set and AutoFree is true, this strategy handles the node's destruction
    /// (e.g., fade out, shatter). When null, falls back to QueueFree.
    /// </summary>
    [Export]
    public DestroyStrategy? OnFinishDestroyStrategy { get; set; }

    /// <summary>
    /// The longest one <see cref="Play"/>, or a clip that plays by itself (autoplay), may run, in game
    /// seconds: past it the effect finishes as if its clip had ended. 0 is no limit. It stands still while
    /// the effect is paused and slows with the game.
    /// </summary>
    [Export(PropertyHint.Range, "0,60,0.1,or_greater,suffix:s")]
    public float MaxSeconds { get; set; }

    /// <summary>
    /// The animation component discovered in <see cref="_Ready"/> — this node itself when it
    /// implements <see cref="IAnimComponent"/>, otherwise the first such child. Null for
    /// effects with no art to animate.
    /// </summary>
    protected IAnimComponent? AnimComponent { get; private set; }

    private bool _hasFinished;
    private Timer? _limit;

    public override void _Ready()
    {
        AnimComponent = this as IAnimComponent;
        AnimComponent ??= this.GetFirstChildOfInterface<IAnimComponent>();

        if (AnimComponent != null)
        {
            AnimComponent.AnimFinished += OnAnimFinished;
            // Art that plays by itself never passes through Play.
            if (AnimComponent.IsPlaying())
            {
                StartLimit();
            }
        }
    }

    /// <summary>
    /// Plays the specified animation by name, starting a new completion. A clip that could never finish
    /// (no animator, no such clip, or a looping one) completes the effect at once with an error.
    /// </summary>
    public void Play(StringName animName)
    {
        _hasFinished = false;
        _limit?.Stop();
        if (AnimComponent == null || !AnimComponent.HasAnimation(animName) || AnimComponent.IsAnimationLooping(animName))
        {
            JmoLogger.Error(this, $"One-shot clip '{animName}' is missing or loops; the effect finishes at once.");
            MarkFinished();
            return;
        }

        StartLimit();
        AnimComponent.StartAnim(animName);
    }

    /// <summary>
    /// Selects a random animation from available variants and plays it.
    /// Uses the provided RNG for deterministic seeded results.
    /// </summary>
    public void PlayRandom(Random rng)
    {
        var anims = AnimComponent?.GetAnimationList();
        if (anims == null || anims.Length == 0)
        {
            MarkFinished();
            return;
        }

        Play(SelectRandomAnimation(anims, rng));
    }

    /// <summary>
    /// Selects a random animation name from the provided array.
    /// Pure function extracted for testability.
    /// </summary>
    public static string SelectRandomAnimation(string[] animations, Random rng)
    {
        if (animations.Length == 0) { return string.Empty; }
        return animations[rng.Next(animations.Length)];
    }

    /// <summary>
    /// Marks the effect complete and dispatches <see cref="OnEffectFinished"/>, at most once per <see cref="Play"/>.
    /// Call from any non-animation completion trigger (duration timer, degenerate fallback).
    /// </summary>
    protected void MarkFinished()
    {
        if (_hasFinished) { return; }
        _hasFinished = true;
        _limit?.Stop();
        OnEffectFinished();
    }

    /// <summary>
    /// Called when the effect finishes. Override to add custom cleanup behavior.
    /// Base implementation runs the destroy strategy (or QueueFree) and fires EffectFinished
    /// once destruction has completed.
    /// </summary>
    protected virtual void OnEffectFinished()
    {
        if (AutoFree && OnFinishDestroyStrategy != null)
        {
            OnFinishDestroyStrategy.Destroy(this, RaiseEffectFinished);
            return;
        }

        RaiseEffectFinished();
        if (AutoFree)
        {
            QueueFree();
        }
    }

    /// <summary>Raises <see cref="EffectFinished"/> — C# forbids derived types from invoking a base-declared event.</summary>
    protected void RaiseEffectFinished()
    {
        EffectFinished.Invoke();
    }

    private void StartLimit()
    {
        if (!(MaxSeconds > 0f) || !float.IsFinite(MaxSeconds) || !IsInsideTree())
        {
            return;
        }

        if (_limit == null)
        {
            _limit = GameClock.AddPhysicsTimer(this, "MaxSeconds", oneShot: true);
            _limit.Timeout += MarkFinished;
        }

        _limit.Start(MaxSeconds);
    }

    private void OnAnimFinished(StringName _)
    {
        MarkFinished();
    }
}
