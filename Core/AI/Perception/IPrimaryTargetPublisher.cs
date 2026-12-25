namespace Jmodot.Core.AI.Perception;

/// <summary>
/// A node that writes the entity's main target to the blackboard under
/// <see cref="Jmodot.Implementation.AI.BB.BBDataSig.PrimaryTargetMemory"/>. Editor checks look for one before a
/// goal, check or attack that reads that key is accepted, so an implementer must be a <c>[Tool]</c> script.
/// </summary>
public interface IPrimaryTargetPublisher
{
}
