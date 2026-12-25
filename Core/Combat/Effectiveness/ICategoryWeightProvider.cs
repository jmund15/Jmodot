namespace Jmodot.Core.Combat.Effectiveness;

using Jmodot.Core.Identification;

/// <summary>
///     Optional capability answering how strongly an entity carries a <see cref="Category"/> (1.0 =
///     intrinsic/fully; lower = weakly acquired). Consumed by the effectiveness resolver as a weight
///     lookup; absence yields 1.0. The game implements it on whatever acquires categories; the library
///     never learns what gave the strength.
/// </summary>
public interface ICategoryWeightProvider
{
    float GetWeight(Category category);
}
