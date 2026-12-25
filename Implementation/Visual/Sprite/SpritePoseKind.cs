namespace Jmodot.Implementation.Visual.Sprite;

/// <summary>The role a pose plays on <see cref="SpritePosePlayer"/>; at most one is live at a time.</summary>
public enum SpritePoseKind
{
    /// <summary>No pose is live.</summary>
    None,

    /// <summary>The wind-up that announces an attack.</summary>
    Tell,

    /// <summary>The window after an attack in which the actor is exposed.</summary>
    Opening,

    /// <summary>A charge cut off before it released.</summary>
    Cancel,

    /// <summary>An actor's reaction to being struck: a lean toward or away from the hit.</summary>
    Reaction,
}
