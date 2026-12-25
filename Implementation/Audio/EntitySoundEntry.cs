namespace Jmodot.Implementation.Audio;

using System.Linq;
using Godot;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;

/// <summary>
/// Whether an animation's sound plays once (<see cref="OneShot"/>) or re-issues at
/// <see cref="EntitySoundEntry.CadenceInterval"/> while the animation keeps running
/// (<see cref="Cadence"/> — footsteps, looped hums).
/// </summary>
public enum PlayMode
{
    /// <summary>Plays the sound a single time on animation start.</summary>
    OneShot = 0,

    /// <summary>Re-issues the sound every <c>CadenceInterval</c> seconds until the animation stops or is superseded.</summary>
    Cadence = 1,
}

/// <summary>
/// One per-animation row of an <see cref="EntitySoundProfile"/>: the animation name matched
/// against the orchestrator's <c>AnimStarted</c> events, the sound it plays, and how it plays.
/// Unknown animations are silently ignored (documented design rule).
/// </summary>
[GlobalClass, Tool]
public partial class EntitySoundEntry : Resource, IResourceConfigurationWarnings, IAgentConfigurationWarnings
{
    /// <summary>Animation name matched against the orchestrator's AnimStarted events.</summary>
    [Export] public StringName? Animation { get; set; }

    /// <summary>Sound played for this animation. A null Sound drops the request at play (graceful, one-time warning).</summary>
    [Export] public SoundProfile? Sound { get; set; }

    /// <summary>OneShot plays once; Cadence re-issues while the animation runs.</summary>
    [Export] public PlayMode PlayMode { get; set; } = PlayMode.OneShot;

    /// <summary>Seconds between Cadence re-issues. Only read in Cadence mode.</summary>
    [Export] public float CadenceInterval { get; set; } = 0.5f;

    public string[] GetResourceConfigurationWarnings()
        => HasNoName
            ? new[] { "Animation is empty, so this entry never plays." }
            : System.Array.Empty<string>();

    /// <summary>
    /// Faults the name when <paramref name="agent"/>'s entity has clips and none is called <see cref="Animation"/>,
    /// with or without a direction ending.
    /// </summary>
    public string[] GetAgentWarnings(Node agent)
    {
        if (HasNoName) { return System.Array.Empty<string>(); }
        var clips = ConfigWarnings.EntityOf(agent).GetChildrenOfType<AnimationPlayer>()
            .SelectMany(player => player.GetAnimationList())
            .ToArray();
        string name = Animation!; // HasNoName returned above.
        if (clips.Length == 0 || clips.Any(clip => clip == name || clip.StartsWith(name + "_", System.StringComparison.Ordinal)))
        {
            return System.Array.Empty<string>();
        }
        return new[] { $"Animation '{name}' is not a clip on any AnimationPlayer here, so this sound never plays." };
    }

    private bool HasNoName => Animation == null || Animation.IsEmpty;
}
