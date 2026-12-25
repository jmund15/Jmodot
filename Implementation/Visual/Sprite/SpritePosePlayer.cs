namespace Jmodot.Implementation.Visual.Sprite;

using System;
using System.Linq;
using Godot;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Components;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Visual.Effects;

/// <summary>
/// Plays one procedural pose at a time on an entity's sprites: a tell, an opening or a cancelled
/// charge. The player writes no sprite property; each frame a pose is live it samples
/// <see cref="SpritePoseDriver"/> and submits the result as a layer to <see cref="SpritePoseLayers"/>,
/// and plays the profile's tint through the entity's <see cref="VisualEffectController"/>.
/// </summary>
/// <remarks>
/// A pose is live from <see cref="Begin"/> until <see cref="End"/> or, for a play-once profile, the end
/// of its ramp-in. <see cref="Current"/> and <see cref="PoseChanged"/> report that liveness; the layer
/// then ramps out and clears itself, so a pose that has ended can still be fading on screen.
/// </remarks>
[GlobalClass, Tool]
public partial class SpritePosePlayer : Node, IComponent, IBlackboardProvider
{
    private SpritePoseLayers? _layers;
    private VisualEffectController? _effects;
    private SpritePoseProfile? _profile;
    private SpritePoseKind _current;
    private float _elapsed;
    private float? _endedAt;
    private float _tiltSign = 1f;

    public (StringName Key, object Value)? Provision => (BBDataSig.SpritePosePlayer, this);

    public bool IsInitialized { get; private set; }

    public event Action Initialized = delegate { };

    /// <summary>The kind of the live pose, or <see cref="SpritePoseKind.None"/>.</summary>
    public SpritePoseKind Current => _current;

    /// <summary>Raised with the new kind when a pose begins, and with <see cref="SpritePoseKind.None"/> when it ends.</summary>
    public event Action<SpritePoseKind> PoseChanged = delegate { };

    public override string[] _GetConfigurationWarnings()
    {
        var missing = ConfigWarnings.RequireEntitySibling<SpritePoseLayers>(this,
            "No SpritePoseLayers on this entity — a pose has no writer to show it on the sprites.");
        return (missing == null ? Array.Empty<string>() : new[] { missing })
            .Concat(base._GetConfigurationWarnings() ?? []).ToArray();
    }

    public override void _Ready() => SetProcess(false);

    public bool Initialize(IBlackboard bb)
    {
        if (!this.TryGetFirstCompanionOfType(out _layers) || _layers == null)
        {
            JmoLogger.Error(this, "No SpritePoseLayers on the entity — the pose player cannot run.");
            return false;
        }

        bb.TryGet(BBDataSig.VisualEffectController, out _effects);
        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize() { }

    public Node GetUnderlyingNode() => this;

    /// <summary>
    /// Starts <paramref name="profile"/> as the live pose, replacing any live one. A null profile, or the
    /// kind <see cref="SpritePoseKind.None"/>, is a no-op that replaces nothing.
    /// <paramref name="tiltSign"/> (+1 or -1) picks the side the profile tilt leans to.
    /// </summary>
    /// <exception cref="Jmodot.Implementation.Shared.GodotExceptions.ResourceConfigurationException">
    /// <paramref name="profile"/> fails <see cref="SpritePoseProfile.Validate"/>.</exception>
    public void Begin(SpritePoseKind kind, SpritePoseProfile? profile, float tiltSign = 1f)
    {
        if (profile == null || _layers == null || kind == SpritePoseKind.None) { return; }

        profile.Validate();
        StopTint();

        _profile = profile;
        _tiltSign = tiltSign;
        _elapsed = 0f;
        _endedAt = null;
        var changed = _current != kind;
        _current = kind;
        if (profile.Tint != null) { _effects?.PlayEffect(profile.Tint); }
        SetProcess(true);
        if (changed) { PoseChanged.Invoke(kind); }
    }

    /// <summary>Ends the live pose when it is of <paramref name="kind"/>; the layer ramps out and clears. Otherwise a no-op.</summary>
    public void End(SpritePoseKind kind)
    {
        if (_current != kind || kind == SpritePoseKind.None) { return; }

        _endedAt ??= _elapsed;
        MarkEnded();
    }

    public override void _Process(double delta)
    {
        if (_profile == null || _layers == null) { return; }

        _elapsed += (float)delta;
        var sample = SpritePoseDriver.Sample(_profile.Scale, _profile.TremblePixels, _profile.TrembleHz,
            _profile.RampIn, _profile.RampOut, _profile.Hold, _elapsed, _endedAt,
            _profile.Tilt, _profile.TiltHz, _tiltSign);

        if (sample.Ended && _current != SpritePoseKind.None) { MarkEnded(); }

        if (sample.Finished)
        {
            _layers.Clear(this);
            _profile = null;
            SetProcess(false);
            return;
        }

        _layers.Set(this, new SpritePoseLayer(sample.Scale, sample.Offset, sample.TiltDegrees));
    }

    public override void _ExitTree()
    {
        MarkEnded();
        _layers?.Clear(this);
        _profile = null;
        SetProcess(false);
        base._ExitTree();
    }

    private void MarkEnded()
    {
        if (_current == SpritePoseKind.None) { return; }

        _current = SpritePoseKind.None;
        StopTint();
        PoseChanged.Invoke(SpritePoseKind.None);
    }

    private void StopTint()
    {
        if (_profile?.Tint is { } tint) { _effects?.StopEffect(tint); }
    }
}
