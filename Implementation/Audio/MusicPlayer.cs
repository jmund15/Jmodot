namespace Jmodot.Implementation.Audio;

using System;
using System.Collections.Generic;
using System.Linq;
using Core.Audio;
using Godot;
using Shared;

/// <summary>
/// Plays the music that is asked for. A node holds a track for as long as it wants that music; the highest hold is heard,
/// the newest one among equals, and a change crossfades. A hold ends when its owner releases it or leaves play, and with
/// none left the last track fades out. A track that is held but not heard waits where it stopped. Music plays on while
/// the tree is paused.
/// </summary>
public partial class MusicPlayer : Node
{
    // A loading hitch must not skip a fade.
    private const double LongestFadeStep = 0.1;

    // A level of exactly 0 has no value in decibels.
    private const float Inaudible = 0.0001f;

    private readonly NodeClaims<MusicRequest> _holds;
    private readonly List<MusicVoice> _voices = new();
    private readonly HashSet<MusicTrack> _reportedEmpty = new();
    private bool _reportedBus;
    private ulong _lastStep;
    private long _asked;

    public MusicPlayer()
    {
        ProcessMode = ProcessModeEnum.Always;
        _holds = new NodeClaims<MusicRequest>(this);
        _holds.Changed += OnHoldsChanged;
    }

    /// <summary>The audio bus the music plays on; one that does not exist falls back to Master.</summary>
    public StringName Bus { get; set; } = "Music";

    /// <summary>The track that is heard now or is fading in, or null when none is asked for.</summary>
    public MusicTrack? Current { get; private set; }

    /// <summary>
    /// Asks for <paramref name="track"/> until <paramref name="owner"/> releases it or leaves play. A second hold by one
    /// owner replaces its first; the same hold again changes nothing. A track without a sound is reported once and
    /// changes nothing.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> or <paramref name="track"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The owner or this player is outside the tree.</exception>
    public void Hold(Node owner, MusicTrack track, MusicRank rank)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(track);
        if (track.Stream == null)
        {
            if (_reportedEmpty.Add(track))
            {
                JmoLogger.Warning(this, $"Music track '{track.ResourcePath}' has no Stream and is not played.");
            }
            return;
        }
        if (_holds.TryGet(owner, out var held) && held.Track == track && held.Rank == rank) { return; }

        _holds.Hold(owner, new MusicRequest(track, rank, ++_asked));
    }

    /// <summary>Ends the hold of <paramref name="owner"/>; nothing happens when it held nothing.</summary>
    public void Release(Node owner) => _holds.Release(owner);

    // Real time, not the frame's delta: slow motion does not slow the engine's audio either.
    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksUsec();
        double elapsed = _lastStep == 0 ? 0.0 : (now - _lastStep) / 1_000_000.0;
        _lastStep = now;
        Advance(Math.Min(elapsed, LongestFadeStep));
    }

    /// <summary>Moves every fade on by <paramref name="realSeconds"/>.</summary>
    internal void Advance(double realSeconds)
    {
        for (int i = _voices.Count - 1; i >= 0; i--)
        {
            var voice = _voices[i];
            bool heard = voice.Track == Current;
            float seconds = heard ? voice.Track.FadeInSeconds : voice.Track.FadeOutSeconds;
            float target = heard ? 1f : 0f;
            // A fade of 0, or one that is not a number, jumps.
            voice.Level = seconds > 0f ? Mathf.MoveToward(voice.Level, target, (float)(realSeconds / seconds)) : target;

            bool silent = !heard && voice.Level <= 0f;
            if (silent && !IsHeld(voice.Track))
            {
                End(voice);
                continue;
            }
            voice.Output.StreamPaused = silent;
            voice.Output.VolumeDb = voice.Track.VolumeDb + Loudness(voice.Level);
        }
    }

    // Equal power, so that two tracks that cross sound equally loud all the way through.
    private static float Loudness(float level) => Mathf.LinearToDb(Mathf.Max(Mathf.Sin(level * Mathf.Pi / 2f), Inaudible));

    // A plain loop: asked every frame for each waiting track.
    private bool IsHeld(MusicTrack track)
    {
        foreach (var request in _holds.Values)
        {
            if (request.Track == track) { return true; }
        }
        return false;
    }

    private void OnHoldsChanged()
    {
        Current = _holds.Values
            .OrderByDescending(request => request.Rank)
            .ThenByDescending(request => request.Order)
            .Select(request => request.Track)
            .FirstOrDefault();
        if (Current is { } winner && _voices.TrueForAll(voice => voice.Track != winner)) { _voices.Add(Start(winner)); }
        Advance(0.0);
    }

    private MusicVoice Start(MusicTrack track)
    {
        var output = new AudioStreamPlayer { Stream = track.Stream, Bus = ResolveBus(), VolumeDb = Loudness(0f) };
        var voice = new MusicVoice(track, output);
        AddChild(output);
        // A file that is not set to loop ends: while it is still wanted, or while it fades away.
        output.Finished += () =>
        {
            if (IsHeld(track)) { output.Play(); }
            else { End(voice); }
        };
        output.Play();
        return voice;
    }

    private void End(MusicVoice voice)
    {
        _voices.Remove(voice);
        voice.Output.Stop();
        voice.Output.QueueFree();
    }

    private StringName ResolveBus()
    {
        if (AudioServer.GetBusIndex(Bus) != -1) { return Bus; }

        if (!_reportedBus)
        {
            _reportedBus = true;
            JmoLogger.Warning(this, $"Audio bus '{Bus}' does not exist; music plays on Master.");
        }
        return "Master";
    }

    private readonly record struct MusicRequest(MusicTrack Track, MusicRank Rank, long Order);

    private sealed class MusicVoice
    {
        public MusicVoice(MusicTrack track, AudioStreamPlayer output)
        {
            Track = track;
            Output = output;
        }

        public MusicTrack Track { get; }

        public AudioStreamPlayer Output { get; }

        public float Level { get; set; }
    }
}
