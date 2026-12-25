namespace Jmodot.Implementation.Stats.Mechanics;

using Core.Stats.Mechanics;
using Jmodot.Core.Shared.Attributes;

/// <summary>
///     Defines the data for a continuous dash or lunge mechanic.
/// </summary>
[GlobalClass, Tool]
public partial class DashMechanicData : MechanicData // Also inherits from the base class
{
    /// <summary>Has no effect yet: no code reads dash mechanic data.</summary>
    [Export] public float Speed { get; private set; } = 50.0f;

    /// <summary>Has no effect yet: no code reads dash mechanic data.</summary>
    [Export(PropertyHint.Range, "0.1, 2.0, 0.05")]
    public float Duration { get; private set; } = 0.2f;

    // You could add more properties specific to dashing
    /// <summary>Has no effect yet: no code reads dash mechanic data.</summary>
    [Export, RequiredExport] public Curve EasingCurve { get; private set; } = null!;
    /// <summary>Has no effect yet: no code reads dash mechanic data.</summary>
    [Export] public bool IgnoreGravityDuringDash { get; private set; } = true;
}
