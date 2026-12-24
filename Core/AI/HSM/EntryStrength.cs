namespace Jmodot.Core.AI.HSM;

/// <summary>
/// How hard an entry rule pushes. The numbers share one scale with <see cref="StateGuard"/>: a rule takes over
/// when its number is the higher one.
/// </summary>
public enum EntryStrength
{
    /// <summary>Takes over an Open state.</summary>
    Normal = 1,

    /// <summary>Takes over an Open or Steady state.</summary>
    Strong = 2,

    /// <summary>Takes over every state but a Final one.</summary>
    Unstoppable = 3,
}
