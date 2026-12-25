namespace Jmodot.Implementation.Visual.Animation.Sprite;

using Godot;
using Jmodot.Core.Shared;
using Jmodot.Core.Visual.Animation.Sprite;
using Jmodot.Core.Visual.Animation.Variants;
using Jmodot.Implementation.Shared;

/// <summary>
/// Contributes one authored label — "1", "2" — chosen per animation entry by a shared
/// <see cref="VariantSelector"/>, so an entity with two hurt clips varies which one plays without
/// its states knowing variation exists.
/// </summary>
/// <remarks>
/// It is an adapter, not a selection policy: the selector stays pure and
/// this class owns the per-entity state a pure selector cannot — the call ordinal, the roll, and
/// the record of what is currently playing.
/// </remarks>
[GlobalClass, Tool]
public partial class SelectedAnimVariantSource : AnimVariantSource
{
    /// <summary>
    /// The labels this source picks between, in authoring order. Unset (empty) contributes no
    /// variant, leaving the base name exactly as the state authored it.
    /// </summary>
    [Export] public string[] VariantLabels { get; set; } = System.Array.Empty<string>();

    /// <summary>
    /// How the label is picked. Unset (null) contributes no variant — a source with labels but no
    /// selector is an unfinished authoring state, not a request for label 0.
    /// </summary>
    [Export] public VariantSelector? Selector { get; set; }

    /// <summary>
    /// The base names this source varies. Unset (empty) varies EVERY base name the orchestrator
    /// composes, which is only correct when every clip on the entity has the full label set.
    /// </summary>
    [Export] public string[] AppliesToBaseNames { get; set; } = System.Array.Empty<string>();

    private IRng? _rng;
    // Kept per base name, so a clip played in between does not move another's cycle.
    private readonly System.Collections.Generic.Dictionary<StringName, (int Ordinal, int Index)> _played = new();
    private string _currentVariant = string.Empty;

    /// <inheritdoc />
    public override string? RngSeedKind => Selector == null ? null : SeedKinds.AnimVariant;

    /// <inheritdoc />
    public override void SetRng(IRng rng) => _rng = rng;

    /// <inheritdoc />
    public override string GetAnimVariant() => _currentVariant;

    /// <inheritdoc />
    /// <remarks>
    /// The ordinal and the roll are both produced HERE, at the <see cref="VariantSelector.Select"/>
    /// call, never latched by an earlier collaborator — a cycle ordinal supplied after resolution
    /// sticks at 0 and the entity plays row 0 forever.
    /// <para>
    /// A draw landing on the row already playing is rotated to the next row. The animator's
    /// change signal fires on CHANGE, so re-requesting the playing clip raises nothing and does not
    /// restart it: a repeated draw reads in-game as a dropped animation, not as a repeat.
    /// </para>
    /// </remarks>
    public override string SelectAnimVariant(StringName baseName)
    {
        if (Selector == null || VariantLabels.Length == 0 || !VariesBaseName(baseName))
        {
            return _currentVariant = string.Empty;
        }

        var (ordinal, lastIndex) = _played.TryGetValue(baseName, out var last) ? last : (-1, -1);
        ordinal++;
        var context = new VariantContext(ordinal, VariantLabels.Length, _rng?.GetRndFloat() ?? 0f);

        var index = Selector.Select(in context);
        if (VariantLabels.Length > 1 && index == lastIndex)
        {
            index = (index + 1) % VariantLabels.Length;
        }

        _played[baseName] = (ordinal, index);
        return _currentVariant = VariantLabels[index];
    }

    /// <inheritdoc />
    public override System.Collections.Generic.IReadOnlyList<string> PossibleVariants(StringName baseName)
        => Selector == null || !VariesBaseName(baseName) ? System.Array.Empty<string>() : VariantLabels;

    private bool VariesBaseName(StringName baseName)
    {
        if (AppliesToBaseNames.Length == 0)
        {
            return true;
        }

        return System.Array.IndexOf(AppliesToBaseNames, baseName.ToString()) >= 0;
    }
}
