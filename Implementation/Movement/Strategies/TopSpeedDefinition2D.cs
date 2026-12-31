namespace Jmodot.Implementation.Movement.Strategies;

using Core.Combat.EffectDefinitions;
using Core.Shared;
using Core.Shared.Attributes;
using Core.Stats;

/// <summary>
/// A share of the top speed a body reaches with one of its ways of moving, worked out from its own stat sheet. Use it for
/// a speed that must follow the body's, such as the pace its run clip is drawn for.
/// </summary>
[GlobalClass, Tool]
public partial class TopSpeedDefinition2D : BaseFloatValueDefinition, IRowText
{
    /// <summary>The way of moving. Its top speed is taken before any bonus or slow, so a slowed body does not move the mark.</summary>
    [Export, RequiredExport] public ProportionalMovementStrategy2D Movement { get; private set; } = null!;

    /// <summary>The share of the top speed: 0.9 is nine tenths of it.</summary>
    [Export(PropertyHint.Range, "0.01,2,0.01,or_greater")] public float Share { get; private set; } = 1f;

    public string RowText => $"{RowWords.Percent(Share)} of top speed";

    public override float ResolveFloatValue(IStatProvider? stats)
        => stats == null || Movement == null ? 0f : Movement.BaseTopSpeed(stats) * Share;
}
