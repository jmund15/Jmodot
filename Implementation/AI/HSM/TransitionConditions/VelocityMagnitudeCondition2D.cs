namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using Jmodot.Core.Shared;
using Core.AI.BB;
using Jmodot.Core.AI;
using Jmodot.Core.Movement;
using Jmodot.Implementation.AI.BB;


[GlobalClass, Tool]
public partial class VelocityMagnitudeCondition2D : AICondition
{
    public override string RowText
        => $"Speed {_numericalCondition.InWords()} {RowWords.Number(_velocityThreshold)}";

    /// <summary>The speed to compare against, in pixels per second. Speed counts every direction.</summary>
    [Export] private float _velocityThreshold;

    /// <summary>How the creature's speed is compared with the threshold. Below passes while it is slower, Above while it is faster.</summary>
    [Export] private NumericalConditionType _numericalCondition;

    public override bool Check(Godot.Node agent, IBlackboard bb)
    {
        var charController = bb.Get<ICharacterController2D>(BBDataSig.CharacterController)!;
        var velocity = charController.Velocity;
        return _numericalCondition.CalculateFloatCondition(velocity.Length(), _velocityThreshold);
    }
}
