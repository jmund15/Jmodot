// --- ConstConsideration.cs ---
namespace Jmodot.Implementation.AI.UtilityAI;

using Godot;
using Jmodot.Core.AI.BB;

/// <summary>
/// Returns a constant utility score. Useful as a baseline or default action.
/// </summary>
[GlobalClass, Tool]
public partial class ConstConsideration : UtilityConsideration
{
    /// <summary>The score, always. Higher makes this choice more likely to win.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float ConstValue { get; set; } = 0.5f;

    protected override float CalculateBaseScore(IBlackboard context)
    {
        return ConstValue;
    }
}
