namespace Jmodot.Implementation.Visual.Animation.Speed;

/// <summary>
/// The state one consumer of a speed profile owns. A composite profile keeps one of these for each of its
/// modifiers and hands a modifier only its own.
/// </summary>
public struct AnimSpeedState
{
    /// <summary>Seconds since the consumer started.</summary>
    public float ElapsedTime;

    /// <summary>What a modifier resolved or has counted, in a type of its own. Null until it writes one.</summary>
    public object? Data;

    /// <summary>The state of each modifier, by its place in the profile. Copies of this struct share it.</summary>
    internal AnimSpeedState[]? PerModifier;

    public static readonly AnimSpeedState Default = default;
}
