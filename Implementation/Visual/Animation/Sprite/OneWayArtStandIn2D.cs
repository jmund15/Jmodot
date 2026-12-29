namespace Jmodot.Implementation.Visual.Animation.Sprite;

using System.Collections.Generic;
using Godot;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.Shared;

/// <summary>
/// Shows art drawn facing right only until the other directions are drawn. When the clip for the way the body faces has
/// no tracks, the right-facing clip plays in its place and the sprite is turned, mirrored for the left half. A direction
/// that gets its drawing plays it, with nothing to change here.
/// </summary>
[GlobalClass, Tool]
public partial class OneWayArtStandIn2D : Node
{
    /// <summary>Turns the clip request into the facing this reads.</summary>
    [Export, RequiredExport] public AnimationOrchestrator Orchestrator { get; private set; } = null!;

    /// <summary>The player whose clips are stood in for.</summary>
    [Export, RequiredExport] public AnimationPlayer Player { get; private set; } = null!;

    /// <summary>The sprite to turn. It is left as authored while a clip with a drawing of its own plays.</summary>
    [Export, RequiredExport] public Sprite2D Sprite { get; private set; } = null!;

    private StringName? _standIn;

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
        {
            SetProcess(false);
            return;
        }

        this.ValidateRequiredExports();
    }

    // Each drawn frame, after the physics ticks that ask for clips.
    public override void _Process(double delta)
    {
        var playing = Player.CurrentAnimation;
        if (string.IsNullOrEmpty(playing)) { return; }

        if (_standIn != null && playing == _standIn)
        {
            Turn();
            return;
        }

        if (RightFacing(playing) is { } drawn)
        {
            _standIn = drawn;
            var position = Player.CurrentAnimationPosition;
            Player.Play(drawn);
            Player.Seek(position, update: true);
            Turn();
        }
        else if (_standIn != null)
        {
            _standIn = null;
            Sprite.FlipH = false;
            Sprite.Rotation = 0f;
        }
    }

    public override string[] _GetConfigurationWarnings()
        => new List<string>(ConfigWarnings.SetupFaults(this)).ToArray();

    private void Turn()
    {
        var facing = new Vector2(Orchestrator.CurrentAnimationDirection.X, Orchestrator.CurrentAnimationDirection.Z);
        Sprite.FlipH = facing.X < -0.01f;
        Sprite.Rotation = Sprite.FlipH ? new Vector2(-facing.X, -facing.Y).Angle() : facing.Angle();
    }

    // The right-facing twin of an undrawn clip, or null when the clip is drawn or has no drawn twin.
    private StringName? RightFacing(string clip)
    {
        if (Player.GetAnimation(clip).GetTrackCount() > 0) { return null; }
        if (!Orchestrator.DirectionLabels.TryGetValue(Vector3.Right, out var right)) { return null; }

        var cut = clip.LastIndexOf(Orchestrator.DirectionSuffixSeparator, System.StringComparison.Ordinal);
        if (cut < 0) { return null; }

        StringName drawn = clip[..cut] + Orchestrator.DirectionSuffixSeparator + right;
        return Player.HasAnimation(drawn) && Player.GetAnimation(drawn).GetTrackCount() > 0 ? drawn : null;
    }
}
