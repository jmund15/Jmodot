namespace Jmodot.Core.Audio;

/// <summary>What is asking for music. A higher one is heard over a lower one.</summary>
public enum MusicRank
{
    Scene = 0,
    Area = 10,
    Encounter = 20,
    Boss = 30,
    Overlay = 40,
}
