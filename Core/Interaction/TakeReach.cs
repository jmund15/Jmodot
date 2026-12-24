namespace Jmodot.Core.Interaction;

/// <summary>How close a thing is to being taken or used by one <see cref="ITaker3D"/>. A later value is closer.</summary>
public enum TakeReach
{
    /// <summary>The taker cannot take it: the wrong kind, spent, or no room for it.</summary>
    None,

    /// <summary>The taker could take it, but not from here or not at this moment.</summary>
    Far,

    /// <summary>The taker can take it now.</summary>
    InReach,

    /// <summary>The one thing the taker's next press takes.</summary>
    Next,
}
