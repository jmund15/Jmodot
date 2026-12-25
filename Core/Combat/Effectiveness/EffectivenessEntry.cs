namespace Jmodot.Core.Combat.Effectiveness;

using Godot;
using Jmodot.Core.Identification;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// One directional row in an <see cref="EffectivenessChart" />: "when an <see cref="Attacker"/>
/// (or any descendant) hits a <see cref="Defender" /> (or any descendant), the hit's incoming
/// damage is scaled by <see cref="Multiplier" /> (or suppressed when <see cref="Kind" /> is
/// <see cref="EffectivenessCellKind.Immunity" />)". Directional — no reverse-swap.
/// </summary>
[GlobalClass, Tool]
public partial class EffectivenessEntry : Resource
{
    /// <summary>Category the hitting side must be or descend from for this row to match. Required.</summary>
    [Export, RequiredExport] public Category Attacker { get; private set; } = null!;
    /// <summary>Category the hit side must be or descend from for this row to match. Required.</summary>
    [Export, RequiredExport] public Category Defender { get; private set; } = null!;
    /// <summary>Scale applied to a matching hit's incoming damage: <c>1.0</c> is neutral, below it
    /// resists, above it amplifies, and <c>0</c> suppresses the hit entirely. Must be non-negative —
    /// a negative value is out of contract and <see cref="EffectivenessChart.Validate"/> throws on it
    /// at load — and must stay at <c>1.0</c> on an <see cref="EffectivenessCellKind.Immunity"/> row,
    /// which substitutes its own scale.</summary>
    [Export(PropertyHint.Range, "0,5,0.01,or_greater")] public float Multiplier
    {
        // The editor hides the number on an Immunity row, so there it reads and saves as the neutral one. The
        // number set before stays, and shows again when the row scales again.
        get => Engine.IsEditorHint() && this.Kind == EffectivenessCellKind.Immunity ? 1.0f : this._multiplier;
        private set => this._multiplier = value;
    }
    private float _multiplier = 1.0f;

    /// <summary>Whether the row scales the hit by <see cref="Multiplier"/> or suppresses it outright.
    /// <see cref="EffectivenessCellKind.Immunity"/> substitutes its own multiplier, so in the editor such a
    /// row hides <see cref="Multiplier"/> and saves it as the neutral <c>1.0</c>.</summary>
    [Export] public EffectivenessCellKind Kind
    {
        get => this._kind;
        private set
        {
            this._kind = value;
            // The Inspector caches the property list; without this the hidden/shown state of
            // Multiplier only catches up when the designer reselects the resource.
            if (Engine.IsEditorHint()) { this.NotifyPropertyListChanged(); }
        }
    }
    private EffectivenessCellKind _kind = EffectivenessCellKind.Scaling;

    /// <summary>Tie-break between rows that match a pair at equal specificity: the higher value
    /// wins. Rows still tied fall back to name order and flag an ambiguous tie.</summary>
    [Export] public int Priority { get; private set; } = 0;

    /// <summary>
    /// The one legality rule for an authored row's value: <see cref="EffectivenessChart.Validate"/> throws on
    /// it at load, so whatever writes a chart must call it and never emit a row it rejects. Rejects a negative or non-finite
    /// <paramref name="multiplier"/>, and a non-neutral one on an
    /// <see cref="EffectivenessCellKind.Immunity"/> row where it is inert. <paramref name="reason"/>
    /// names the violated clause for the caller's message.
    /// </summary>
    public static bool IsValueLegal(float multiplier, EffectivenessCellKind kind, out string reason)
    {
        // Reversed comparison: every comparison against NaN is false, so `multiplier < 0f` would let a
        // NaN through, and a non-finite operand reads as immune at hit time.
        if (!(multiplier >= 0f) || !float.IsFinite(multiplier))
        {
            reason = "has a negative or non-finite Multiplier";
            return false;
        }
        if (kind == EffectivenessCellKind.Immunity && multiplier != 1.0f)
        {
            reason = "is Immunity with a Multiplier other than 1.0, where the Multiplier is inert";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        if (property["name"].AsStringName() == PropertyName.Multiplier && this.Kind == EffectivenessCellKind.Immunity)
        {
            property["usage"] = (int)(PropertyUsageFlags.NoEditor | PropertyUsageFlags.ScriptVariable);
        }
    }

    #region Test Helpers
#if TOOLS
    internal void SetAttacker(Category value) => Attacker = value;
    internal void SetDefender(Category value) => Defender = value;
    internal void SetMultiplier(float value) => Multiplier = value;
    internal void SetKind(EffectivenessCellKind value) => Kind = value;
    internal void SetPriority(int value) => Priority = value;
#endif
    #endregion
}
