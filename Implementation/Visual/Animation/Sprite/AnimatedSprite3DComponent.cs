namespace Jmodot.Implementation.Visual.Animation.Sprite;

using System;
using Core.Visual.Animation.Sprite;

using Godot;
using Core.Visual.Sprite;
using Shared;

/// <summary>
/// An IAnimComponent and ISpriteComponent implementation that directly inherits from AnimatedSprite3D.
/// This component is designed to be added directly to a scene as a node. It combines the functionality
/// of Godot's AnimatedSprite3D with the contracts required by the Jmodot animation system.
/// This approach is simpler for direct scene setup but less flexible than the composition-based wrapper.
/// </summary>
[GlobalClass]
public partial class AnimatedSprite3DComponent : AnimatedSprite3D, IAnimComponent, ISpriteComponent
{
    // --- IAnimComponent Events ---
    public event Action<StringName> AnimStarted = delegate { };
    public event Action<StringName> AnimFinished = delegate { };
    public event Action<StringName> AnimStopped = delegate { };

    public override void _Ready()
    {
        base._Ready();

        // Connect the base class's signals to our interface's events.
        // AnimationChanged is a reliable signal that fires as soon as Play() is called.
        this.AnimationChanged += () => AnimStarted?.Invoke(this.Animation);
        this.AnimationFinished += () => AnimFinished?.Invoke(this.Animation);
    }

    // --- IAnimComponent Implementation ---

    public void StartAnim(StringName animName)
    {
        // Add a check for robustness to prevent Godot errors for non-existent animations.
        if (this.SpriteFrames.HasAnimation(animName))
        {
            this.Play(animName);
        }
        else
        {
            JmoLogger.Error(this, $"Animation '{animName}' not found in SpriteFrames for node '{this.Name}'.");
        }
    }

    public void UpdateAnim(StringName animName, AnimUpdateMode mode = AnimUpdateMode.MaintainTime)
    {
        if (this.Animation == animName && mode != AnimUpdateMode.Reset) { return; }
        if (SpriteFrames == null) { return; }

        if (SpriteFrames.HasAnimation(animName))
        {
            // Capture state before switching
            float currentPos = GetCurrAnimationPosition();
            float currentLen = GetCurrAnimationLength();
            float normalizedPos = (currentLen > 0) ? (currentPos / currentLen) : 0f;
            bool completed = IsCompleted();

            this.Play(animName);

            if (completed && mode != AnimUpdateMode.Reset && !IsAnimationLooping(animName))
            {
                SeekPos(GetCurrAnimationLength());
                return;
            }

            switch (mode)
            {
                case AnimUpdateMode.Reset:
                    // Play() defaults to frame 0, so we're good.
                    break;

                case AnimUpdateMode.MaintainTime:
                    ShowFrameAt(currentPos);
                    break;

                case AnimUpdateMode.MaintainPercent:
                    float newLen = GetCurrAnimationLength();
                    if (newLen > 0)
                    {
                        ShowFrameAt(normalizedPos * newLen);
                    }
                    break;
            }
        }
        else
        {
            JmoLogger.Error(this, $"Cannot update to animation '{animName}': not found in SpriteFrames for node '{this.Name}'.");
        }
    }

    public void PauseAnim() => this.Pause();
    public void StopAnim()
    {
        // Capture before Stop() so listeners learn what was terminated. Godot's
        // AnimatedSprite3D.Stop() emits no AnimationFinished signal, so AnimStopped
        // is the only teardown notification a listener gets (parity with
        // AnimationPlayerComponent.StopAnim).
        var stoppedAnim = this.Animation;
        this.Stop();
        AnimStopped.Invoke(stoppedAnim);
    }
    bool IAnimComponent.IsPlaying() => base.IsPlaying();
    public bool HasAnimation(StringName animName) => this.SpriteFrames.HasAnimation(animName);
    public StringName GetCurrAnimation() => this.Animation;
    float IAnimComponent.GetSpeedScale() => this.SpeedScale;
    void IAnimComponent.SetSpeedScale(float speedScale) => this.SpeedScale = speedScale;

    // --- Time-Based Synchronization (Frame <-> Time Mapping) ---
    public void SeekPos(float time, bool updateNow = true)
    {
        if (!ShowFrameAt(time)) { return; }

        if (time >= GetCurrAnimationLength() && !IsAnimationLooping(Animation))
        {
            // Left playing on its last frame, the engine would report a finish when that frame elapses.
            SetFrameAndProgress(Frame, 1f);
            Pause();
        }
    }

    // Where the engine leaves a one-shot that ran out, and where SeekPos puts one seeked to its end.
    private bool IsCompleted()
        => !base.IsPlaying()
           && SpriteFrames.HasAnimation(Animation)
           && Frame == SpriteFrames.GetFrameCount(Animation) - 1
           && FrameProgress >= 1f;

    // A clip switch keeps its place through this, so a turn onto a shorter clip still finishes.
    private bool ShowFrameAt(float time)
    {
        if (SpriteFrames == null || !SpriteFrames.HasAnimation(Animation)) { return false; }

        float fps = (float)SpriteFrames.GetAnimationSpeed(Animation);
        if (fps <= 0) { return false; }

        // Convert Time (seconds) -> Frame Index
        int targetFrame = Mathf.FloorToInt(time * fps);
        int maxFrame = SpriteFrames.GetFrameCount(Animation) - 1;

        // Clamp to ensure we don't crash or loop unexpectedly during a seek
        this.Frame = Mathf.Clamp(targetFrame, 0, maxFrame);
        return true;
    }

    public float GetCurrAnimationLength()
    {
        if (SpriteFrames == null || !SpriteFrames.HasAnimation(Animation)) { return 0f; }

        float fps = (float)SpriteFrames.GetAnimationSpeed(Animation);
        if (fps <= 0) { return 0f; }

        // Length = Total Frames / FPS
        return SpriteFrames.GetFrameCount(Animation) / fps;
    }

    public float GetAnimationLength(StringName animName)
    {
        if (SpriteFrames == null || !SpriteFrames.HasAnimation(animName)) { return 0f; }

        float fps = (float)SpriteFrames.GetAnimationSpeed(animName);
        if (fps <= 0) { return 0f; }

        return SpriteFrames.GetFrameCount(animName) / fps;
    }

    public float GetCurrAnimationPosition()
    {
        if (SpriteFrames == null || !SpriteFrames.HasAnimation(Animation)) { return 0f; }

        float fps = (float)SpriteFrames.GetAnimationSpeed(Animation);
        if (fps <= 0) { return 0f; }

        // Position = Current Frame / FPS
        return this.Frame / fps;
    }
    public string[] GetAnimationList()
    {
        return SpriteFrames.GetAnimationNames();
    }

    public bool IsAnimationLooping(StringName animName)
    {
        return SpriteFrames?.GetAnimationLoop(animName) ?? false;
    }

    // --- ISpriteComponent Implementation ---

    public float GetSpriteHeight()
    {
        // The size can vary per frame, so we get the texture of the current frame.
        if (SpriteFrames == null || string.IsNullOrEmpty(Animation)) { return 0f; }
        var texture = SpriteFrames.GetFrameTexture(Animation, Frame);
        return texture?.GetHeight() * PixelSize * Scale.Y ?? 0f;
    }

    public float GetSpriteHalfHeight() => GetSpriteHeight() / 2f;

    public float GetSpriteWidth()
    {
        if (SpriteFrames == null || string.IsNullOrEmpty(Animation)) { return 0f; }
        var texture = SpriteFrames.GetFrameTexture(Animation, Frame);
        return texture?.GetWidth() * PixelSize * Scale.X ?? 0f;
    }

    public Texture2D? GetTexture()
    {
        if (SpriteFrames == null || string.IsNullOrEmpty(Animation)) { return null; }
        return SpriteFrames.GetFrameTexture(Animation, Frame);
    }

    // Note: The properties FlipH, FlipV, and Offset are already part of the base Sprite3D class,
    // so the interface contract is fulfilled automatically by inheritance.

    public Node GetUnderlyingNode() => this;
}
