namespace Jmodot.Core.AI.HSM;

/// <summary>How hard a running state is to break into. An entry rule takes over when its <see cref="EntryStrength"/> is above it.</summary>
public enum StateGuard
{
    /// <summary>Any rule takes over.</summary>
    Open = 0,

    /// <summary>Strong and Unstoppable rules take over.</summary>
    Steady = 1,

    /// <summary>Only Unstoppable rules take over.</summary>
    Locked = 2,

    /// <summary>Nothing takes over.</summary>
    Final = 3,
}
