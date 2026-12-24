namespace Jmodot.Implementation.Audio;

using Godot;

/// <summary>
/// A per-request play order submitted to <see cref="IAudioDirector.Play"/>. Carries the
/// <see cref="SoundProfile"/> to play and, for positional profiles, the world position of the
/// source. All presentation (volume/bus/priority/spatial mode) lives on the immutable profile;
/// this struct carries only per-request state, so a single authored profile can drive many
/// concurrent plays without shared mutable state.
/// </summary>
/// <param name="PitchScale">Pitch and speed of this one play: 1 is as recorded, 2 an octave up. It multiplies the
/// profile's own random pitch.</param>
public readonly record struct SoundRequest(SoundProfile Profile, Vector3 Position, float PitchScale = 1f);
