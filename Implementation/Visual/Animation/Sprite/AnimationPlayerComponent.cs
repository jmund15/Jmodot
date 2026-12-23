namespace Jmodot.Implementation.Visual.Animation.Sprite;

using Godot;
using System;
using Core.Visual.Animation.Sprite;
using Shared;

[Tool]
[GlobalClass]
public partial class AnimationPlayerComponent : AnimationPlayer, IAnimComponent
{
    public event Action<StringName> AnimStarted = delegate { };
    public event Action<StringName> AnimFinished = delegate { };
    public event Action<StringName> AnimStopped = delegate { };

    // Wider than the engine's float-equality tolerance, so the end still lies ahead of the carried time.
    private const double FinishMarginSeconds = 0.001;

    public override void _Ready()
    {
        AnimationStarted += animName => AnimStarted.Invoke(animName);
        AnimationFinished += animName => AnimFinished.Invoke(animName);
    }

    public void StartAnim(StringName animName)
    {
        if (HasAnimation(animName))
        {
            Play(animName);
        }
        else
        {
            JmoLogger.Error(this, $"Animation '{animName}' not found in AnimationPlayer '{Name}'.");
        }
    }
    public void StopAnim()
    {
        // Capture the active anim BEFORE Stop() so listeners can know what was
        // terminated (parity with AnimStarted's name argument). Godot's Stop()
        // emits no AnimationFinished, so AnimStopped is the only signal a
        // dependent listener (AnimationVisibilityCoordinator, etc.) gets.
        var stoppedAnim = CurrentAnimation;
        this.Stop();
        AnimStopped.Invoke(stoppedAnim);
    }
    public void UpdateAnim(StringName animName, AnimUpdateMode mode = AnimUpdateMode.MaintainTime)
    {
        if (CurrentAnimation == animName && mode != AnimUpdateMode.Reset) { return; }

        if (HasAnimation(animName))
        {
            // Capture state
            double currentPos = CurrentAnimationPosition;
            double currentLen = CurrentAnimationLength;
            double normalizedPos = (currentLen > 0) ? (currentPos / currentLen) : 0.0;
            bool unfinished = currentPos < currentLen;
            bool completed = !IsPlaying() && currentLen > 0 && !unfinished;

            Play(animName);

            if (completed && mode != AnimUpdateMode.Reset && !IsAnimationLooping(animName))
            {
                Seek(CurrentAnimationLength, true);
                return;
            }

            switch (mode)
            {
                case AnimUpdateMode.Reset:
                    // Play defaults to start
                    break;

                case AnimUpdateMode.MaintainTime:
                    CarryTime(currentPos, unfinished);
                    break;

                case AnimUpdateMode.MaintainPercent:
                    double newLen = CurrentAnimationLength;
                    if (newLen > 0)
                    {
                        CarryTime(normalizedPos * newLen, unfinished);
                    }
                    break;
            }
        }
        else
        {
            // Don't stop a valid animation just because the new one doesn't exist.
            JmoLogger.Error(this, $"Cannot update to animation '{animName}': not found in AnimationPlayer '{Name}'.");
        }
    }

    // The engine reports a finish only when playback crosses the end. A time carried onto or past a
    // shorter clip's end never crosses it, so an unfinished clip lands just short of the end instead.
    private void CarryTime(double time, bool unfinished)
    {
        if (unfinished && !IsAnimationLooping(CurrentAnimation))
        {
            time = Math.Max(0.0, Math.Min(time, CurrentAnimationLength - FinishMarginSeconds));
        }

        Seek(time, true);
    }

    // // Since AnimationPlayer names are StringName, we need this override
    // public new bool HasAnimation(string animName)
    // {
    //     return base.HasAnimation(animName);
    // }

    public void SeekPos(float time, bool updateNow = true) => Seek(time, updateNow);
    public void FastForward(float time) => Advance(time);
    public StringName GetCurrAnimation() => CurrentAnimation;
    public float GetCurrAnimationLength() => (float)CurrentAnimationLength;
    public float GetAnimationLength(StringName animName)
    {
        if (HasAnimation(animName))
        {
            var anim = GetAnimation(animName);
            return (float)anim.Length;
        }
        return 0f;
    }
    public float GetCurrAnimationPosition() => (float)CurrentAnimationPosition;
    //public float GetSpeedScale() => (float)SpeedScale;
    public new void SetSpeedScale(float speedScale) => SpeedScale = speedScale; // 'new' keyword to hide base member
    public void PauseAnim() => Pause(); // Map interface to concrete implementation

    public string[] GetAnimationList()
    {
        var library = GetAnimationLibrary(new StringName(""));
        if (library == null) { return []; }
        var names = library.GetAnimationList();
        var result = new string[names.Count];
        for (int i = 0; i < names.Count; i++)
        {
            result[i] = names[i];
        }
        return result;
    }

    public bool IsAnimationLooping(StringName animName)
    {
        if (!HasAnimation(animName)) { return false; }
        var anim = GetAnimation(animName);
        return anim != null && anim.LoopMode != Godot.Animation.LoopModeEnum.None;
    }

    public Node GetUnderlyingNode() => this;
}
