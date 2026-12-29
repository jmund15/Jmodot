namespace Jmodot.Implementation.Combat;

using System.Collections.Generic;
using Core.Combat;
using Core.Shared;
using Core.Shared.Attributes;
using GCol = Godot.Collections;

/// <summary>
/// One swing of a 2D melee attack: the clip that shows it, when and where it hits, and what a hit does.
/// <see cref="Jmodot.Implementation.AI.HSM.MeleeAttackState2D"/> plays it.
/// </summary>
[GlobalClass, Tool]
public partial class MeleeAttack2D : Resource, IResourceConfigurationWarnings
{
    /// <summary>The clip that shows the swing, without its direction, as in punch.</summary>
    [ExportGroup("Clip")]
    [Export, RequiredExport] public StringName Clip { get; private set; } = new();

    /// <summary>
    /// How far into the clip the blow shows. The clip up to here is played faster or slower so that this frame comes up
    /// as the attack starts to hit.
    /// </summary>
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float BlowAt { get; private set; } = 0.1f;

    /// <summary>The warning time before the attack can hit. Longer is easier to dodge.</summary>
    [ExportGroup("Timing")]
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float Windup { get; private set; } = 0.1f;

    /// <summary>How long the attack can hit after the windup.</summary>
    [Export(PropertyHint.Range, "0.01,5,0.01,or_greater,suffix:s")] public float Active { get; private set; } = 0.1f;

    /// <summary>How long the attack goes on after it stops hitting. 0 lasts until the clip ends.</summary>
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float Recovery { get; private set; }

    /// <summary>The area that hits. Its own X axis points the way the attacker faces.</summary>
    [ExportGroup("Hit")]
    [Export, RequiredExport] public Shape2D Shape { get; private set; } = null!;

    /// <summary>How far in front of the hitbox the middle of the area sits.</summary>
    [Export(PropertyHint.Range, "0,500,1,or_greater,suffix:px")] public float Reach { get; private set; }

    /// <summary>Speed the attacker gains the way it faces as the attack starts to hit. Negative steps back.</summary>
    [Export(PropertyHint.Range, "-2000,2000,1,or_less,or_greater,suffix:px/s")] public float Lunge { get; private set; }

    /// <summary>
    /// How long the attacker is carried at <see cref="Lunge"/> from the moment the attack starts to hit, then stops
    /// where it is. 0 gives the Lunge once and leaves the body's own movement to slow it.
    /// </summary>
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float LungeSeconds { get; private set; }

    /// <summary>What a hit does to its target.</summary>
    [Export] public GCol.Array<CombatEffectFactory> Effects { get; private set; } = new();

    /// <summary>
    /// How long after the attack starts a press for the next one counts. An earlier press is forgotten. Unused in a
    /// list of one that does not loop.
    /// </summary>
    [ExportGroup("Combo")]
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float QueueFrom { get; private set; } = 0.1f;

    /// <summary>
    /// How long after the attack ends a press for the next one still counts. Unused in a list of one that does not loop.
    /// </summary>
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float ChainWindow { get; private set; } = 0.2f;

    public string[] GetResourceConfigurationWarnings()
        => Effects.Count == 0
            ? new[] { "Effects is empty, so a hit does nothing." }
            : System.Array.Empty<string>();
}
