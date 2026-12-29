namespace Jmodot.Implementation.AI.HSM.TransitionConditions;

using System.Linq;
using Actors;
using BB;
using Core.AI;
using Core.AI.BB;
using Core.Input;
using Jmodot.Core.Shared;
using Jmodot.Core.Shared.Attributes;
using Shared;

/// <summary>What <see cref="InputAngle2D"/> measures the move input against.</summary>
public enum InputAngleReference
{
    Velocity,
    Facing,
    Wall
}

/// <summary>
/// Passes while the angle between the move input and the body's velocity, facing or a wall it touches lies between
/// <see cref="Min"/> and <see cref="Max"/>. No input passes nothing, and neither does a reference that is not there,
/// unless the condition is <see cref="Inverted"/>.
/// </summary>
[GlobalClass, Tool]
public partial class InputAngle2D : AICondition, IResourceConfigurationWarnings, IAgentConfigurationWarnings
{
    private const float SlackDegrees = 0.01f;

    private InputAngleReference _against;

    /// <summary>The two-axis input measured, such as movement.</summary>
    [Export, RequiredExport] public InputAction MoveAction { get; private set; } = null!;

    /// <summary>
    /// What the input is measured against: the way the body is moving, the way it faces, or straight into a wall it is
    /// touching.
    /// </summary>
    [Export]
    public InputAngleReference Against
    {
        get => _against;
        private set
        {
            _against = value;
            NotifyPropertyListChanged();
        }
    }

    /// <summary>The smallest angle that passes. 0 points the same way.</summary>
    [Export(PropertyHint.Range, "0,180,1,suffix:°")] public float Min { get; private set; }

    /// <summary>The largest angle that passes. 180 points the opposite way.</summary>
    [Export(PropertyHint.Range, "0,180,1,suffix:°")] public float Max { get; private set; } = 180f;

    /// <summary>Which physics layers count as a wall. Leave characters out, so pushing one is not pushing a wall.</summary>
    [Export(PropertyHint.Layers2DPhysics)] public uint WallLayers { get; private set; } = uint.MaxValue;

    /// <summary>
    /// Ticked: passes exactly when it would not otherwise, so also with no input or no wall touched. Use it for "not
    /// pushing into a wall".
    /// </summary>
    [Export] public bool Inverted { get; private set; }

    public override string RowText
        => (Inverted ? "Not: " : "")
           + $"{RowWords.Slot(MoveAction)} input {RowWords.Number(Min)}° to {RowWords.Number(Max)}° from "
           + Against switch
           {
               InputAngleReference.Velocity => "velocity",
               InputAngleReference.Facing => "facing",
               _ => "straight into a wall",
           };

    public override bool Check(Node agent, IBlackboard bb) => InRange(agent, bb) != Inverted;

    private bool InRange(Node agent, IBlackboard bb)
    {
        if (!bb.TryGet<IIntentSource>(BBDataSig.IntentSource, out var source) || source == null
            || !source.GetPhysicsIntents().TryGetValue(MoveAction, out var intent)
            || !intent.TryGetVector2(out var stick) || stick!.Value.IsZeroApprox())
        {
            return false;
        }

        var input = stick.Value;
        if (Against == InputAngleReference.Facing)
        {
            return bb.TryGet<FacingComponent2D>(BBDataSig.Facing2D, out var facing) && Within(input, facing!.Direction);
        }

        if (!bb.TryGet<MovementComponent2D>(BBDataSig.Movement2D, out var mover)) { return false; }

        return Against == InputAngleReference.Velocity
            ? Within(input, mover!.Velocity)
            : mover!.TouchedWalls(WallLayers).Any(normal => Within(input, -normal));
    }

    private bool Within(Vector2 input, Vector2 reference)
    {
        if (reference.IsZeroApprox()) { return false; }

        var degrees = Mathf.Abs(Mathf.RadToDeg(input.AngleTo(reference)));
        return degrees >= Min - SlackDegrees && degrees <= Max + SlackDegrees;
    }

    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        if (property["name"].AsStringName() == PropertyName.WallLayers && Against != InputAngleReference.Wall)
        {
            property["usage"] = (long)PropertyUsageFlags.NoEditor;
        }
    }

    public string[] GetResourceConfigurationWarnings()
        => Min > Max ? [$"Min ({Min}) is above Max ({Max}), so no angle passes."] : [];

    public string[] GetAgentAdvice(Node agent)
    {
        var missing = Against == InputAngleReference.Facing
            ? ConfigWarnings.RequireEntitySibling<FacingComponent2D>(agent, "Needs a FacingComponent2D on this entity.")
            : ConfigWarnings.RequireEntitySibling<MovementComponent2D>(agent, "Needs a MovementComponent2D on this entity.");
        return missing == null ? [] : [missing];
    }
}
