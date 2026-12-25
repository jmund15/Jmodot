namespace Jmodot.Implementation.AI.HSM;

using System.Collections.Generic;
using System.Linq;
using BehaviorTree;
using Core.AI;
using Core.AI.BB;
using Shared;
using Shared.GodotExceptions;

    /// <summary>
    /// A state run by a behavior tree: the <see cref="BehaviorTree"/> child runs while the state does, ticked by it.
    /// When the tree ends it starts over in place, unless the state says where to go next.
    /// </summary>
    [GlobalClass, Tool]
    public partial class BTState : State
    {
        /// <summary>Where to go when the tree succeeds. Empty means the tree starts over and this state stays.</summary>
        [Export(PropertyHint.NodeType, "State")]
        public State? OnSuccessGoTo { get; private set; }

        /// <summary>Where to go when the tree fails. Empty means the tree starts over and this state stays.</summary>
        [Export(PropertyHint.NodeType, "State")]
        public State? OnFailureGoTo { get; private set; }

        private BehaviorTree _tree = null!; // Set in OnInit, exception thrown if missing
        private State? _next;

        protected override void OnInit()
        {
            if (!this.TryGetFirstChildOfType(out BehaviorTree? tree, false) || tree == null)
            {
                throw new NodeConfigurationException($"BTState '{Name}' requires a child node of type BehaviorTree.", this);
            }

            _tree = tree;
            _tree.Init(Agent, BB);
            _tree.TreeFinishedLoop += OnTreeFinishLoop;
        }

        protected override void OnEnter()
        {
            base.OnEnter();

            _next = null;
            _tree.Enter();
        }

        protected override void OnProcessFrame(float delta)
        {
            base.OnProcessFrame(delta);
            _tree.Frame(delta);
        }

        protected override void OnSettled(float delta) => _tree.Tick(delta);

        protected override void OnExit()
        {
            base.OnExit();

            _tree.Exit();
        }

        private void OnTreeFinishLoop(TaskStatus treeStatus)
        {
            JmoLogger.Debug(this, $"[BT] BehaviorTree finished loop with status: {treeStatus}");
            _next = treeStatus == TaskStatus.Success ? OnSuccessGoTo : OnFailureGoTo;
            if (!_next.IsValid())
            {
                _next = null;
                _tree.StartOver();
                return;
            }

            Finish(_next);
        }

        // A leave that was refused or had to wait is asked again; the ended tree stays stopped meanwhile.
        protected override void CheckFinished()
        {
            if (_next != null) { Finish(_next); }
        }

        public override string[] _GetConfigurationWarnings()
        {
            var warnings = new List<string>();

            if (!this.TryGetFirstChildOfType<BehaviorTree>(out _, false))
            {
                warnings.Add("BTState must contain a child of type BehaviorTree.");
            }

            WarnUnreachable(OnSuccessGoTo, nameof(OnSuccessGoTo));
            WarnUnreachable(OnFailureGoTo, nameof(OnFailureGoTo));

            // Concatenate warnings from the base State class.
            return warnings.Concat(base._GetConfigurationWarnings()).ToArray();

            void WarnUnreachable(State? target, string field)
            {
                if (target == null || IsCommittableTarget(target, canPropagateUp: true)) { return; }
                warnings.Add($"{field.Capitalize()} names '{target.Name}', which no state around this one holds, so the move never "
                    + "happens. Pick a state beside this one or beside a state around it.");
            }
        }

        #region Test Helpers
#if TOOLS
        internal void SetGoTo(State? onSuccess, State? onFailure)
        {
            OnSuccessGoTo = onSuccess;
            OnFailureGoTo = onFailure;
        }
#endif
        #endregion
    }
