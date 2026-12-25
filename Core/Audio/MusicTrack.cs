namespace Jmodot.Core.Audio;

using Core.Shared;
using Godot;

/// <summary>One piece of music: its sound, how loud it is and how it fades.</summary>
[GlobalClass, Tool]
public partial class MusicTrack : Resource, IResourceConfigurationWarnings
{
    /// <summary>The music. It starts again when it ends, also when the file is not set to loop.</summary>
    [Export] public AudioStream? Stream { get; set; }

    /// <summary>Louder or quieter than the file is.</summary>
    [Export(PropertyHint.Range, "-40,12,0.5,suffix:dB")] public float VolumeDb { get; set; }

    /// <summary>How long it takes to reach full volume when it comes to be heard. 0 starts at once.</summary>
    [Export(PropertyHint.Range, "0,10,0.1,or_greater,suffix:s")] public float FadeInSeconds { get; set; } = 1f;

    /// <summary>How long it takes to fade away when it is no longer heard. 0 stops at once.</summary>
    [Export(PropertyHint.Range, "0,10,0.1,or_greater,suffix:s")] public float FadeOutSeconds { get; set; } = 1f;

    public string[] GetResourceConfigurationWarnings() =>
        Stream == null ? ["Stream is empty, so holding this track asks for no music."] : [];
}
