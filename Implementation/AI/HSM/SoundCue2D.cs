namespace Jmodot.Implementation.AI.HSM;

using Godot;
using Jmodot.Core.Shared.Attributes;

/// <summary>A sound that goes with a move: a child of the state, heard from where the body is.</summary>
[GlobalClass, Tool]
public partial class SoundCue2D : StateCue
{
    /// <summary>The sound. An AudioStreamRandomizer varies its file or its pitch from one time to the next.</summary>
    [Export, RequiredExport] public AudioStream Stream { get; set; } = null!;

    /// <summary>How loud, in decibels. 0 plays the file as it is.</summary>
    [Export(PropertyHint.Range, "-40,12,0.5,suffix:dB")] public float VolumeDb { get; set; }

    private AudioStreamPlayer2D _player = null!;

    public override void _Ready()
    {
        base._Ready();
        if (Engine.IsEditorHint()) { return; }
        // Two, so the end of one is not cut off by the next.
        _player = new AudioStreamPlayer2D { Stream = Stream, VolumeDb = VolumeDb, MaxPolyphony = 2 };
        AddChild(_player);
    }

    protected override void Act()
    {
        if (Body is { } body) { _player.GlobalPosition = body.GlobalPosition; }
        _player.Play();
    }
}
