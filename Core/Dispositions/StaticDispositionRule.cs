namespace Jmodot.Core.Dispositions;

using Godot;

/// <summary>
///     A fixed verdict, whatever the query holds. The common case for an authored relationship.
/// </summary>
[GlobalClass, Tool]
public partial class StaticDispositionRule : DispositionRule
{
    /// <summary>The attitude, always.</summary>
    [Export] public Disposition Value { get; private set; } = Disposition.Neutral;
    /// <summary>
    /// How strongly the attitude counts when a creature chooses between targets. Larger values are picked over
    /// smaller ones.
    /// </summary>
    [Export(PropertyHint.Range, "0.0,2.0,0.05")] public float Intensity { get; private set; } = 1.0f;

    public override DispositionResult Evaluate(in DispositionQuery query) => new(Value, Intensity);

    #region Test Helpers
#if TOOLS
    internal void SetValue(Disposition value) => Value = value;
    internal void SetIntensity(float value) => Intensity = value;
#endif
    #endregion
}
