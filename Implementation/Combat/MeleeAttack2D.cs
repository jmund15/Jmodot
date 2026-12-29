namespace Jmodot.Implementation.Combat;

using System.Collections.Generic;
using Core.Combat;
using Core.Shared;
using Core.Shared.Attributes;
using Godot;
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

    /// <summary>The area that hits. Its own X axis points the way the attacker faces. Not used for a facing in Area By Facing.</summary>
    [ExportGroup("Hit")]
    [Export, RequiredExport] public Shape2D Shape { get; private set; } = null!;

    /// <summary>How far in front of the hitbox the middle of Shape sits. Not used for a facing in Area By Facing.</summary>
    [Export(PropertyHint.Range, "0,500,1,or_greater,suffix:px")] public float Reach { get; private set; }

    /// <summary>
    /// For a swing whose art is not the same turned: per facing, the area as a rectangle measured from the hitbox, not
    /// turned with the attacker. A facing not listed takes <see cref="Shape"/> at <see cref="Reach"/>.
    /// </summary>
    [Export] public GCol.Dictionary<Vector2, Rect2> AreaByFacing { get; private set; } = new();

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

    /// <summary>The <see cref="AreaByFacing"/> entry for an attacker that faces <paramref name="facing"/>, if it has one.</summary>
    public Rect2? FindAreaFor(Vector2 facing)
    {
        foreach (var (way, area) in AreaByFacing)
        {
            if (way.Normalized().Dot(facing) > 0.99f) { return area; }
        }

        return null;
    }

    public string[] GetResourceConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (Effects.Count == 0) { warnings.Add("Effects is empty, so a hit does nothing."); }
        foreach (var (way, area) in AreaByFacing)
        {
            if (!area.HasArea()) { warnings.Add($"Area By Facing has an empty rectangle for {way}, so that swing hits nothing."); }
        }

        return warnings.ToArray();
    }
}
