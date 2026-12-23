namespace Jmodot.Implementation.AI.HSM;

using System.Collections.Generic;
using System.Linq;
using BB;
using BehaviorTree;
using Core.Actors;
using Core.AI;
using Core.AI.BB;
using Jmodot.Core.Movement.Strategies;
using Jmodot.Implementation.Movement.Strategies;
using Shared;
using Shared.GodotExceptions;

/// <summary>
    /// A specialized state that acts as a bridge between the State Machine and a Behavior Tree.
    /// When this state is entered, it activates a child BehaviorTree node. It transitions to
    /// other states based on the success or failure of the Behavior Tree's execution.
    /// </summary>
    [GlobalClass, Tool]
    public partial class BTState : State
    {
        /// <summary>
        /// The state to transition to when the Behavior Tree completes with a SUCCESS status.
        /// </summary>
        [Export(PropertyHint.NodeType, "State")]
        protected State _onTreeSuccessState;

        /// <summary>
        /// The state to transition to when the Behavior Tree completes with a FAILURE status.
        /// </summary>
        [Export(PropertyHint.NodeType, "State")]
        protected State _onTreeFailureState;

        /// <summary>
        /// When true, CanExit() returns false while the BT is actively running (Enabled=true).
        /// Prevents declarative transitions from interrupting the BT before its timer/logic completes.
        /// The BT's own terminal status (Success/Failure) remains the authoritative exit mechanism.
        /// </summary>
        [Export] protected bool LockUntilTreeComplete;

        /// <summary>
        /// Optional movement strategy applied while this BTState is active.
        /// Claimed on the movement processor's strategy-override slot on enter and released on exit.
        /// Resolves the processor from <c>BB[BBDataSig.MovementProcessor]</c> in OnInit (fail-fast on missing).
        /// </summary>
        [ExportGroup("Movement Override")]
        [Export] protected BaseMovementStrategy3D? MovementStrategyOverride;

        /// <summary>
        /// True while this state claims the movement processor's single strategy-override slot.
        /// Read by <see cref="Jmodot.Implementation.Movement.Strategies.MovementOverrideNesting"/> so a
        /// descendant that also claims the slot can warn at authoring time instead of silently
        /// having its claim rejected.
        /// </summary>
        public bool ClaimsMovementOverride => MovementStrategyOverride != null;

        private BehaviorTree _tree = null!; // Set in OnInit, exception thrown if missing
        private IMovementProcessor3D? _movementProcessor;
        private StringName? _movementClaimKey;
        private StringName MovementClaimKey => _movementClaimKey ??= OwnedSlot.KeyFor(this);

        protected override void OnInit()
        {
            if (!this.TryGetFirstChildOfType(out BehaviorTree? tree, false) || tree == null)
            {
                throw new NodeConfigurationException($"BTState '{Name}' requires a child node of type BehaviorTree.", this);
            }

            _tree = tree;
            _tree.Init(Agent, BB);
            _tree.TreeFinishedLoop += OnTreeFinishLoop;

            if (MovementStrategyOverride != null)
            {
                if (!BB.TryGet<IMovementProcessor3D>(BBDataSig.MovementProcessor, out _movementProcessor) || _movementProcessor == null)
                {
                    throw new NodeConfigurationException(
                        $"BTState '{Name}' has MovementStrategyOverride but BB.MovementProcessor is not registered.", this);
                }
            }
        }

        protected override void OnEnter()
        {
            base.OnEnter();

            if (MovementStrategyOverride != null && _movementProcessor != null)
            {
                _movementProcessor.TryClaimStrategyOverride(MovementClaimKey, (IMovementStrategy3D)MovementStrategyOverride);
            }

            _tree.Enter();
        }

        protected override void OnExit()
        {
            base.OnExit();

            if (MovementStrategyOverride != null && _movementProcessor != null)
            {
                _movementProcessor.ReleaseStrategyOverride(MovementClaimKey);
            }

            _tree.Exit();
        }

        private void OnTreeFinishLoop(TaskStatus treeStatus)
        {
            JmoLogger.Debug(this, $"[BT] BehaviorTree finished loop with status: {treeStatus}");
            switch (treeStatus)
            {
                case TaskStatus.Failure:
                    if (!_onTreeFailureState.IsValid())
                    {
                        JmoLogger.Warning(this, "Tree failed, but OnTreeFailureState is not set. The BT will restart in this state.");
                        return;
                    }
                    EmitSignal(SignalName.TransitionState, this, _onTreeFailureState, false, true);
                    break;
                case TaskStatus.Success:
                    if (!_onTreeSuccessState.IsValid())
                    {
                        JmoLogger.Warning(this, "Tree succeeded, but OnTreeSuccessState is not set. The BT will restart in this state.");
                        return;
                    }
                    EmitSignal(SignalName.TransitionState, this, _onTreeSuccessState, false, true);
                    break;
                case TaskStatus.Running or TaskStatus.Fresh:
                    JmoLogger.Error(this, "TreeFinishedLoop signal was emitted with a non-terminal status. This indicates a logic error in the BehaviorTree.");
                    break;
            }
        }

        public override bool CanExit(State newState)
        {
            if (LockUntilTreeComplete && _tree.Enabled)
            {
                return false;
            }
            return base.CanExit(newState);
        }

        public override string[] _GetConfigurationWarnings()
        {
            var warnings = new List<string>();

            if (!this.TryGetFirstChildOfType<BehaviorTree>(out _, false))
            {
                warnings.Add("BTState must contain a child of type BehaviorTree.");
            }

            if (_onTreeSuccessState == null)
            {
                warnings.Add("OnTreeSuccessState is not assigned. The state machine will remain in this state upon BT success.");
            }
            else if (Engine.IsEditorHint() && _onTreeSuccessState.GetParent() != GetParent())
            {
                // A common configuration error is pointing to a state in a different FSM.
                // A valid target state should almost always be a sibling.
                warnings.Add("OnTreeSuccessState is not a sibling of this BTState. Ensure it belongs to the same CompoundState.");
            }

            if (_onTreeFailureState == null)
            {
                warnings.Add("OnTreeFailureState is not assigned. The state machine will remain in this state upon BT failure.");
            }
            else if (Engine.IsEditorHint() && _onTreeFailureState.GetParent() != GetParent())
            {
                warnings.Add("OnTreeFailureState is not a sibling of this BTState. Ensure it belongs to the same CompoundState.");
            }

            // Concatenate warnings from the base State class.
            return warnings.Concat(base._GetConfigurationWarnings()).ToArray();
        }

        #region Test Helpers
#if TOOLS
        internal void SetMovementStrategyOverride(BaseMovementStrategy3D? strategy) => MovementStrategyOverride = strategy;
        internal void SetLockUntilTreeComplete(bool value) => LockUntilTreeComplete = value;
#endif
        #endregion
    }
