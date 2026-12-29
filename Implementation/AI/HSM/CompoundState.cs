namespace Jmodot.Implementation.AI.HSM;

using System;
using System.Collections.Generic;
using System.Linq;
using Core.AI;
using Core.AI.BB;
using Core.AI.HSM;
using Debug;
using Shared;
using Shared.GodotExceptions;

/// <summary>
    /// A state that contains and manages a set of substates. It can have one primary
    /// substate active at a time, as well as multiple parallel substates. This is the
    /// core component for building hierarchical state machines.
    /// </summary>
    [GlobalClass, Tool]
    public partial class CompoundState : State, IDebugNestingProvider
    {
        /// <summary>
        /// The state this starts in, and where a finished state goes when it names no next one. Empty means the first
        /// child with no Entry Rules, so never a reaction.
        /// </summary>
        [Export]
        public State? InitialSubState { get; protected set; }

        /// <summary>
        /// The state a finished child returns to: the start state as authored, read once at Init, so a subclass that
        /// swaps <see cref="InitialSubState"/> while it runs does not move it. Null before Init.
        /// </summary>
        public State? StartState { get; private set; }

        /// <summary>
        /// If false, when re-entering this CompoundState, it will resume the last active PrimarySubState
        /// instead of resetting to InitialSubState.
        /// </summary>
        [Export]
        public bool ResetsOnEntry { get; set; } = true;

        /// <summary>
        /// On: as this is entered it starts in the first child whose Entry Rule passes, and in the start state when
        /// none does. For a state whose child has to answer, on that same tick, what brought the body here, such as
        /// a hit.
        /// </summary>
        [Export]
        public bool StartsByRule { get; private set; }

        /// <summary>
        /// If true, a debug overlay will be instantiated to visualize the state machine's activity.
        /// This should typically only be enabled on the root-most CompoundState.
        /// </summary>
        [ExportGroup("Debugging")]
        [Export] private bool _enableDebugView = false;
        /// <summary>The screen corner the debug panel opens in.</summary>
        [Export] private DebugAIPanel.DebugViewPosition _debugViewPosition = DebugAIPanel.DebugViewPosition.TopRight;

        /// <summary>The state this runs, or ran last once it was left. Null until it is first entered.</summary>
        public State? PrimarySubState { get; protected set; }

        /// <summary>
        /// The innermost active state under this compound: descends PrimarySubState while the link is active.
        /// Returns this compound when no substate is active, and null when this compound is not active.
        /// Stops at an inactive link because OnExit keeps PrimarySubState on the last substate for history states.
        /// </summary>
        public State? ActiveLeaf
        {
            get
            {
                State? current = this;
                while (current is CompoundState compound)
                {
                    var next = compound.PrimarySubState;
                    if (next == null || !next.IsActive)
                    {
                        break;
                    }
                    current = next;
                }
                return current.IsActive ? current : null;
            }
        }

        protected override bool OffersMovementOverride => false;

        /// <summary>A compound is ready to be left when the state running inside it is.</summary>
        public override bool CanExit(State newState) => PrimarySubState is not { IsActive: true } inner || inner.CanExit(newState);

        protected override StateGuard InnerGuard => PrimarySubState is { IsActive: true } inner ? inner.GuardInForce : StateGuard.Open;

        public Dictionary<State, bool> FiniteSubStates { get; protected set; } = new();

        private DebugSMComponent? _debugComponent;
        private readonly HashSet<(State from, State to)> _loggedRefusals = new();
        private List<IDebugPanelProvider>? _nestedProviders;

        #region IDebugNestingProvider

        public string DebugTabName => "Behavior";
        public int DebugTabOrder => 0;
        public bool HasDebugData => PrimarySubState.IsValid();

        public IReadOnlyList<IDebugPanelProvider> NestedProviders
        {
            get
            {
                if (_nestedProviders == null)
                {
                    _nestedProviders = new List<IDebugPanelProvider>();
                    foreach (var state in FiniteSubStates.Keys)
                    {
                        foreach (var child in state.GetChildrenOfInterface<IDebugPanelProvider>(false))
                        {
                            _nestedProviders.Add(child);
                        }
                    }
                }
                return _nestedProviders;
            }
        }

        public IDebugPanelProvider? ActiveNestedProvider => null;

        public event Action<IDebugPanelProvider?> ActiveNestedProviderChanged = delegate { };

        private DebugHSMOverviewPanel? _overviewPanel;

        public Control CreateDebugContent()
        {
            _overviewPanel = new DebugHSMOverviewPanel();
            _overviewPanel.Init(this);
            return _overviewPanel;
        }

        public void UpdateDebugContent(double delta)
        {
            _overviewPanel?.Refresh(delta);
        }

        public void OnDebugContentHidden()
        {
            // No expensive work to pause
        }

        #endregion

        [Signal]
        public delegate void EnteredCompoundStateEventHandler();
        [Signal]
        public delegate void ExitedCompoundStateEventHandler();
        [Signal]
        public delegate void TransitionedSubStateEventHandler(State oldState, State newState);

        protected override void OnInit()
        {
            StartState = FindStartState();

            bool dashboardPresent = Agent.TryGetFirstChildOfType<AIDebugDashboard>(out _, true);
            if (_enableDebugView && !Engine.IsEditorHint() && !dashboardPresent)
            {
                _debugComponent = new DebugSMComponent();
                AddChild(_debugComponent);
                _debugComponent.Init(Name, Agent as Node3D);
                _debugComponent.SetDisplayPosition(_debugViewPosition);
            }

            foreach (var child in this.GetChildrenOfType<State>(false))
            {
                child.Init(Agent, BB);
                child.TransitionState -= TransitionFiniteSubState; // Prevent double subscription
                child.TransitionState += TransitionFiniteSubState;
                if (!FiniteSubStates.ContainsKey(child))
                {
                    FiniteSubStates.Add(child, false);
                }
            }
        }

        protected override void OnEnter()
        {
            base.OnEnter();
            var (chosen, rule) = StartsByRule ? FindChildByRule() : default;
            var start = chosen ?? (InitialSubState.IsValid() ? InitialSubState : StartState);
            if (start == null)
            {
                throw new NodeConfigurationException($"CompoundState '{Name}' has no state to start in: InitialSubState is empty and every child has Entry Rules.", this);
            }

            // History State: If ResetsOnEntry is false and PrimarySubState is valid, resume it.
            if (!ResetsOnEntry && PrimarySubState.IsValid())
            {
                FiniteSubStates[PrimarySubState] = true;
                PrimarySubState.Enter();
            }
            else
            {
                PrimarySubState = start;
                FiniteSubStates[PrimarySubState] = true;
                PrimarySubState.Enter();
            }

            if (rule != null && PrimarySubState == chosen)
            {
                foreach (var condition in rule.Conditions)
                {
                    if (condition.IsValid()) { condition.OnUsed(Agent, BB); }
                }
            }

            EmitSignal(SignalName.EnteredCompoundState);
            if (_debugComponent.IsValid()) { _debugComponent.OnEnteredCompoundState(PrimarySubState); }
        }

        // The children in scene order, as they are asked while this runs.
        private (State? Child, StateEntryRule? Rule) FindChildByRule()
        {
            foreach (var child in GetChildren().OfType<State>())
            {
                var rule = child.EntryRules.FirstOrDefault(r => r.IsValid() && r.CanHappen && r.AreConditionsMet(Agent, BB));
                if (rule != null) { return (child, rule); }
            }

            return default;
        }

        protected override void OnExit()
        {
            base.OnExit();
            PrimarySubState?.Exit();
            if(PrimarySubState.IsValid())
            {
                FiniteSubStates[PrimarySubState!] = false; // IsValid() guarantees non-null
            }
            // Note: We don't set PrimarySubState to null here to support History States.

            EmitSignal(SignalName.ExitedCompoundState);
            if (_debugComponent.IsValid()) { _debugComponent.OnExitedCompoundState(); }
        }

        protected override void OnProcessFrame(float delta)
        {
            base.OnProcessFrame(delta);
            PrimarySubState?.ProcessFrame(delta);
        }

        protected override void OnProcessPhysics(float delta)
        {
            base.OnProcessPhysics(delta);
            PrimarySubState?.Advance(delta);
        }

        internal override void Settle(float delta)
        {
            base.Settle(delta);
            PrimarySubState?.Settle(delta);
        }

        // DEPRECATED
        // protected override void OnHandleInput(InputEvent @event)
        // {
        //     base.OnHandleInput(@event);
        //     PrimarySubState?.HandleInput(@event);
        //     foreach (var parallelState in ParallelSubStates.Where(ps => ps.Value))
        //     {
        //         parallelState.Key.HandleInput(@event);
        //     }
        // }

        public virtual void TransitionFiniteSubState(State oldSubState, State newSubState, bool urgent = false, bool canPropagateUp = false)
        {
            if (!newSubState.IsValid())
            {
                JmoLogger.Error(this, $"Attempted to transition from '{oldSubState.Name}' to a null or invalid state.");
                return;
            }

            // Only the running state moves the machine. A late signal can come from a state that was already left, or from
            // inside a compound that was left and still remembers its last state.
            if (PrimarySubState != oldSubState || !oldSubState.IsActive)
            {
                JmoLogger.Debug(this, $"[HSM] Received transition from '{oldSubState.Name}', but current state is '{PrimarySubState?.Name}'. Ignoring stale transition.");
                return;
            }

            // Transition Guard: If not urgent, check if the old state allows exiting.
            // Primarily used for exported StateTransitions in the inspector that don't have all the contextual informtion about the running state.
            if (!urgent && !PrimarySubState.CanExit(newSubState))
            {
                if (_loggedRefusals.Add((PrimarySubState, newSubState)))
                {
                    JmoLogger.Debug(this, $"[HSM] Transition Guard prevents '{PrimarySubState.Name}' from transitioning to '{newSubState}'.");
                }
                return;
            }

            if (canPropagateUp && !FiniteSubStates.ContainsKey(newSubState))
            {
                // Forward the active transition up the hierarchy so the committing
                // CompoundState can call OnUsed on its conditions.
                ActiveRule = oldSubState.ActiveRule;
                MoveCommitted = false;
                EmitSignal(SignalName.TransitionState, this, newSubState, urgent, true);
                ActiveRule = null;
                oldSubState.MoveCommitted = MoveCommitted;
                return;
            }

            // Guard: reject transitions targeting nodes outside this CompoundState's hierarchy.
            // A missing CanPropagateUp=true on a cross-hierarchy transition resource would silently
            // adopt a foreign node as PrimarySubState, corrupting the state machine.
            if (!FiniteSubStates.ContainsKey(newSubState))
            {
                JmoLogger.Error(this, $"Transition target '{newSubState.Name}' is not a child of CompoundState '{Name}'. " +
                    $"The transition resource likely needs CanPropagateUp=true. Transition rejected.");
                return;
            }

            // Below every guard: above them it announced transitions that were then rejected, so a
            // reader reconstructing an entity's state chain from the log saw motion that never happened.
            JmoLogger.Debug(this, $"[HSM] Transition: '{oldSubState.Name}' → '{newSubState.Name}' (urgent={urgent}, propagate={canPropagateUp})");

            PrimarySubState.Exit();
            FiniteSubStates[PrimarySubState] = false;

            _loggedRefusals.Clear();
            oldSubState.MoveCommitted = true;
            PrimarySubState = newSubState;
            FiniteSubStates[PrimarySubState] = true;
            // Read before Enter(): a move made while entering would clear it.
            var committedRule = oldSubState.ActiveRule;

            PrimarySubState.Enter();
            if (committedRule != null)
            {
                foreach (var condition in committedRule.Conditions)
                {
                    if (condition.IsValid())
                    {
                        condition.OnUsed(Agent, BB);
                    }
                }
            }

            EmitSignal(SignalName.TransitionedSubState, oldSubState, newSubState);
            if (_debugComponent.IsValid()) { _debugComponent.OnTransitionedState(oldSubState, newSubState); }
        }



        // Siblings are asked from the top, so an Unstoppable rule listed below a weaker one loses a same-tick tie.
        // A Final state may sit first: winning that tie for good is what its guard says.
        private IEnumerable<string> RuleOrderWarnings()
        {
            var states = GetChildren().OfType<State>().Where(state => state.EntryRules.Any(rule => rule is { CanHappen: true })).ToList();
            var first = states.Find(state => state.EntryRules.Any(rule => rule is { CanHappen: true, Strength: EntryStrength.Unstoppable }));
            if (first == null) { yield break; }

            foreach (var above in states.TakeWhile(state => state != first).Where(state => state.Guard != StateGuard.Final))
            {
                yield return $"'{above.Name}' is listed above '{first.Name}', whose entry rule is Unstoppable, so '{above.Name}' " +
                             $"wins when both pass on one tick. Move '{first.Name}' above it.";
            }
        }

        internal State? FindStartState()
            => InitialSubState.IsValid() ? InitialSubState : GetChildren().OfType<State>().FirstOrDefault(child => child.EntryRules.Count == 0);

        public override string[] _GetConfigurationWarnings()
        {
            var warnings = new List<string>();

            if (FindStartState() == null)
            {
                warnings.Add("No state to start in: InitialSubState is empty and no child state is free of Entry Rules. This CompoundState will fail on entry.");
            }
            else if (InitialSubState != null && InitialSubState.GetParent() != this)
            {
                warnings.Add("InitialSubState must be a direct child of this CompoundState.");
            }

            warnings.AddRange(RuleOrderWarnings());
            if (StartsByRule && !GetChildren().OfType<State>().Any(child => child.EntryRules.Any(rule => rule is { CanHappen: true })))
            {
                warnings.Add("Starts By Rule is on, but no child state has an Entry Rule, so it always starts in the start state.");
            }

            // Important: Concatenate warnings from the base class to include its checks.
            return warnings.Concat(base._GetConfigurationWarnings()).ToArray();
        }
    }
