namespace Jmodot.Implementation.AI.Navigation.Targets;

using System;
using Core.AI.BB;
using Godot;
using Implementation.AI.Perception;
using Implementation.Shared;

/// <summary>
/// Follows one Node3D a component publishes on the blackboard, wherever that node is now. For a target that is chosen by
/// its own component rather than sensed; for a perceived target use <see cref="TrackedTarget3D"/>.
/// </summary>
[GlobalClass, Tool]
public partial class BlackboardNodeTarget3D : MovementTarget3D
{
    /// <summary>Blackboard key the Node3D to follow is published under. Required.</summary>
    [Export] public StringName Key { get; private set; } = new();

    public override void Resolve(Vector3 agentPosition, IBlackboard bb, AIPerceptionManager3D? memory, TargetSample sample)
    {
        sample.Clear();

        if (Key == null || Key.IsEmpty)
        {
            sample.State = TargetSampleState.Unavailable;
            if (sample.TryBeginLog(TargetLogKind.EmptyKey))
            {
                JmoLogger.Error(this, $"BlackboardNodeTarget3D '{ResourceName}' cannot resolve: {EmptyKey}");
            }
            return;
        }

        if (!bb.TryGet<Node3D>(Key, out var node) || !GodotObject.IsInstanceValid(node)) { return; }

        Vector3 position = node!.GlobalPosition;
        sample.SetSingle(new TargetMember(null, node.GetInstanceId(), position, Vector3.Zero, 1f, position,
            JmoMath.HorizontalDistance(agentPosition, position)));
    }

    public override string[] GetResourceConfigurationWarnings()
        => Key == null || Key.IsEmpty ? new[] { EmptyKey } : Array.Empty<string>();

    private const string EmptyKey = "Key is empty. Assign the blackboard key the followed node is published under.";

    #region Test Helpers
#if TOOLS
    internal void SetKeyForTest(StringName key) => Key = key;
#endif
    #endregion
}
