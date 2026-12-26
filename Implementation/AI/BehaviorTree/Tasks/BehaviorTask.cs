namespace Jmodot.Implementation.AI.BehaviorTree.Tasks;

using System.Collections.Generic;
using System.Linq;
using Core.AI.BehaviorTree;
using GColl = Godot.Collections;
using Jmodot.Core.AI;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Combat;
using Jmodot.Core.Shared;
using Shared;
using Shared.GodotExceptions;

/// <summary>
    /// The abstract base class for all nodes in a Behavior Tree.
    /// It manages status, checks, the time limit, the cooldown and the basic execution lifecycle (Enter, Exit, Process).
    /// </summary>
    [GlobalClass, Tool]
    public abstract partial class BehaviorTask : Node, IBehaviorTask
    {
        private TaskStatus _status;
        private bool _exitCalled;
        /// <summary>
        /// Gets or sets the current execution status of the task.
        /// Setting this value will automatically fire the TaskStatusChanged signal.
        /// </summary>
        public TaskStatus Status
        {
            get => _status;
            protected set
            {
                if (_status == value) { return; }
                _status = value;
                // A parent can start this step again inside the signal, so its rest is in force first.
                if (value == TaskStatus.Success) { StartRest(); }
                EmitSignal(SignalName.TaskStatusChanged, (long)_status);
            }
        }

        /// <summary>All must be true to start this step. Not looked at again.</summary>
        [Export] public GColl.Array<AICondition> StartWhen { get; private set; } = new();

        /// <summary>All must be true to start. The step fails as soon as one turns false.</summary>
        [Export] public GColl.Array<AICondition> RunWhile { get; private set; } = new();

        /// <summary>Seconds this step may run. 0 means no limit.</summary>
        [Export(PropertyHint.Range, "0,60,0.05,or_greater,suffix:s")] public float TimeLimit { get; private set; }

        /// <summary>
        /// Up to this many seconds more on top of Time Limit, rolled each time the step starts. Does nothing while
        /// Time Limit is 0.
        /// </summary>
        [Export(PropertyHint.Range, "0,60,0.05,or_greater,suffix:s")] public float RandomExtra { get; private set; }

        /// <summary>Whether running out of time counts as the step failing or succeeding.</summary>
        [Export] public TimeUpResult WhenTimeIsUp { get; private set; }

        /// <summary>Seconds before this step can start again after it succeeds.</summary>
        [Export(PropertyHint.Range, "0,60,0.05,or_greater,suffix:s")] public float Cooldown { get; private set; }

        /// <summary>
        /// How long the step rests, asked as it succeeds: <see cref="Cooldown"/>. A step whose rest also depends on the
        /// creature works that in here. A finite number, 0 or more.
        /// </summary>
        protected virtual float RestSeconds => Cooldown;

        /// <summary>Every check authored on this step: Start When, then Run While.</summary>
        public IEnumerable<AICondition> AllChecks => StartWhen.Concat(RunWhile);

        /// <summary>Whether time alone ends this step, so it can never run forever.</summary>
        public bool HasTimeLimit => TimeLimit > 0f;

        protected Node Agent { get; private set; } = null!;
        protected IBlackboard BB { get; private set; }  = null!;
        public string TaskName { get; private set; } = string.Empty;

        private readonly List<AICondition> _startChecks = new();
        private readonly List<AICondition> _runChecks = new();

        /// <summary>A check slot left empty: the check its author meant is unknown, so the step never starts.</summary>
        private bool _hasEmptyCheckSlot;

        private double _startedAt;
        private float _currentTimeLimit;
        private IRng? _timeLimitRng;
        private bool _warnedNoSeed;
        private SceneTreeTimer? _rest;

        private enum Refusal { None, EmptySlot, Resting, Check }
        private Refusal _refusal;
        private AICondition? _refusedBy;

        private BehaviorTree? _tree;
        private CombatLogMark _startMark;

        /// <summary>The running Start When checks, for a step that reads one between ticks.</summary>
        protected IReadOnlyList<AICondition> StartChecks => _startChecks;

        [Signal]
        public delegate void TaskStatusChangedEventHandler(TaskStatus newStatus);

        public virtual void Init(Node agent, IBlackboard bb)
        {
            this.Agent = agent;
            this.BB = bb;
            this.Status = TaskStatus.Fresh;
            this.TaskName = Name;

            RequireSeconds(nameof(TimeLimit), TimeLimit);
            RequireSeconds(nameof(RandomExtra), RandomExtra);
            RequireSeconds(nameof(Cooldown), Cooldown);
            _rest = null;
            _tree = FindTree();
            _timeLimitRng = RandomExtra > 0f
                ? EntityRngResolver.Resolve(BB, SeedKinds.RandomTimeLimit, Agent, this, this, ref _warnedNoSeed)
                : null;

            _hasEmptyCheckSlot = false;
            (_refusal, _refusedBy) = (Refusal.None, null);
            TakeChecks(StartWhen, _startChecks, nameof(StartWhen));
            TakeChecks(RunWhile, _runChecks, nameof(RunWhile));
        }

        private void RequireSeconds(string field, float seconds)
        {
            if (float.IsFinite(seconds) && seconds >= 0f) { return; }
            throw new NodeConfigurationException($"Step '{Name}' has {field} {seconds}; it must be 0 or more seconds.", this);
        }

        private void TakeChecks(GColl.Array<AICondition> authored, List<AICondition> running, string slot)
        {
            running.Clear();
            running.AddRange(authored.Where(check => check.IsValid()));
            for (var i = 0; i < authored.Count; i++)
            {
                ConfigWarnings.RequireValidSlot($"{slot.Capitalize()}[{i}]", authored[i], this, Agent);
            }

            if (running.Count == authored.Count) { return; }
            _hasEmptyCheckSlot = true;
            JmoLogger.Error(this, $"Step '{Name}' has an empty {slot} slot, so it never starts.");
        }

        private BehaviorTree? FindTree()
        {
            var parent = GetParent();
            while (parent is BehaviorTask) { parent = parent.GetParent(); }
            return parent as BehaviorTree;
        }

        /// <summary>The rest goes on while the state this step sits in is not active.</summary>
        private void StartRest()
        {
            var seconds = RestSeconds;
            if (!(seconds > 0f)) { return; }

            var rest = GameClock.CreateTimer(Agent, seconds);
            _rest = rest;
            rest.Timeout += () =>
            {
                if (_rest == rest) { _rest = null; }
            };
        }

    #region Test Helpers
#if TOOLS
        /// <summary>Adds a check to the running step. Call after <see cref="Init"/>.</summary>
        internal void InjectStartCheck(AICondition check) => _startChecks.Add(check);

        /// <summary>Adds a check to the running step. Call after <see cref="Init"/>.</summary>
        internal void InjectRunCheck(AICondition check) => _runChecks.Add(check);

        internal float CurrentTimeLimitForTest => _currentTimeLimit;

        internal void SetTimes(float limit = 0f, float extra = 0f, float cooldown = 0f, TimeUpResult answer = TimeUpResult.Fail)
        {
            TimeLimit = limit;
            RandomExtra = extra;
            Cooldown = cooldown;
            WhenTimeIsUp = answer;
        }

        /// <summary>Counts the running step's time limit again from now, with the times it holds now.</summary>
        internal void RestartClockForTest()
        {
            if (RandomExtra <= 0f) { _timeLimitRng = null; }
            StartClock();
        }

        /// <summary>Copies the checks, times and cooldown another step was authored with.</summary>
        internal void AdoptFieldsForTest(BehaviorTask other)
        {
            StartWhen.AddRange(other.StartWhen);
            RunWhile.AddRange(other.RunWhile);
            SetTimes(other.TimeLimit, other.RandomExtra, other.Cooldown, other.WhenTimeIsUp);
        }
#endif
    #endregion

        /// <summary>
        /// Template Method: Enters the task. Asks <see cref="ConditionsMet"/> first.
        /// Do not override this. Override OnEnter() for custom logic.
        /// </summary>
        public void Enter()
        {
            _exitCalled = false;
            Status = TaskStatus.Fresh;

            if (!ConditionsMet())
            {
                Status = TaskStatus.Failure;
                return;
            }

            _startMark = CombatLog.MarkNow(BB);
            foreach (var check in _startChecks) { check.OnUsed(Agent, BB); }
            foreach (var check in _runChecks) { check.OnUsed(Agent, BB); }
            StartClock();

            OnEnter();

            // Fresh and already left means the step ended while it started and its parent moved on.
            if (Status == TaskStatus.Fresh && !_exitCalled)
            {
                Status = TaskStatus.Running;
            }
        }

        /// <summary>
        /// Template Method: Unconditionally exits the task (called by parent composite).
        /// Do not override this. Override OnExit() for custom logic.
        /// </summary>
        public void Exit()
        {
            if (!_exitCalled)
            {
                OnExit();
                _exitCalled = true;
            }
            Status = TaskStatus.Fresh;
        }

        /// <summary>
        /// Template Method: Per-frame processing.
        /// Do not override this. Override OnProcessFrame() for custom logic.
        /// Run While and Time Limit are looked at in <see cref="ProcessPhysics"/>, not here.
        /// </summary>
        public void ProcessFrame(float delta)
        {
            if (Status != TaskStatus.Running) { return; }
            OnProcessFrame(delta);
        }

        /// <summary>
        /// Template Method: Per-physics-frame processing. Run While, then Time Limit, end the step here,
        /// so every such end lands on the physics tick.
        /// Do not override this. Override OnProcessPhysics() for custom logic.
        /// </summary>
        public void ProcessPhysics(float delta)
        {
            if (Status != TaskStatus.Running) { return; }

            if (FirstClosed(_runChecks, _startMark) is { } closed)
            {
                JmoLogger.Debug(this, $"[BT] Step '{Name}' stopped: {closed.RowLabel()} turned false.");
                End(TaskStatus.Failure);
                return;
            }

            if (HasTimeLimit && GameClock.NowSeconds - _startedAt >= _currentTimeLimit)
            {
                JmoLogger.Debug(this, $"[BT] Step '{Name}' stopped: its {_currentTimeLimit:F2} s are up.");
                End(WhenTimeIsUp == TimeUpResult.Succeed ? TaskStatus.Success : TaskStatus.Failure);
                return;
            }
            OnProcessPhysics(delta);
        }

        /// <summary>
        /// Override this method to implement the task's entry logic.
        /// </summary>
        protected virtual void OnEnter() { }

        /// <summary>
        /// Override this method to implement the task's cleanup logic.
        /// </summary>
        protected virtual void OnExit() { }

        /// <summary>
        /// Override this method to implement the task's per-frame update logic.
        /// </summary>
        protected virtual void OnProcessFrame(float delta) { }

        /// <summary>
        /// Override this method to implement the task's per-physics-frame update logic.
        /// </summary>
        protected virtual void OnProcessPhysics(float delta) { }

        private void End(TaskStatus result)
        {
            if (!_exitCalled)
            {
                OnExit();
                _exitCalled = true;
            }
            Status = result;
        }

        private void StartClock()
        {
            if (!HasTimeLimit) { return; }

            _startedAt = GameClock.NowSeconds;
            _currentTimeLimit = _timeLimitRng == null
                ? TimeLimit
                : JmoMath.RollInRange(TimeLimit, TimeLimit + RandomExtra, _timeLimitRng.GetRndFloat());
        }

        private AICondition? FirstClosed(List<AICondition> checks, in CombatLogMark since)
        {
            foreach (var check in checks)
            {
                if (!check.Check(Agent, BB, since)) { return check; }
            }
            return null;
        }

        /// <summary>
        /// Whether this step may start now: it is not resting, and every Start When and Run While check is true. An
        /// empty slot counts as false. Asking changes nothing but <see cref="WhyNotStarted"/>.
        /// <para>
        /// <see cref="Composites.ReactiveSelector"/> asks it each tick to decide whether to switch to this step.
        /// </para>
        /// </summary>
        public bool ConditionsMet()
        {
            var (refusal, check) = FindRefusal();
            if (refusal == _refusal && check == _refusedBy) { return refusal == Refusal.None; }

            (_refusal, _refusedBy) = (refusal, check);
            if (refusal == Refusal.None) { return true; }

            JmoLogger.Debug(this, $"[BT] Step '{Name}' does not start: {WhyNotStarted}.");
            return false;
        }

        /// <summary>
        /// What said no the last time this step was asked to start, and what it sees now, such as
        /// "Range 0 to 3 m: target at 4.2 m". Null when the step could start or was never asked.
        /// </summary>
        public string? WhyNotStarted => _refusal switch
        {
            Refusal.EmptySlot => "a check slot is empty",
            Refusal.Resting => $"Cooldown: {RowWords.Number(Mathf.Snapped((float)(_rest?.TimeLeft ?? 0), 0.1f))} s left",
            Refusal.Check => _refusedBy!.Sees(Agent, BB) is { } seen ? $"{_refusedBy.RowLabel()}: {seen}" : _refusedBy.RowLabel(),
            _ => null,
        };

        private (Refusal, AICondition?) FindRefusal()
        {
            if (_hasEmptyCheckSlot) { return (Refusal.EmptySlot, null); }
            if (_rest != null) { return (Refusal.Resting, null); }

            var closed = FirstClosed(_startChecks, _tree?.StartedAt ?? CombatLogMark.Origin)
                ?? FirstClosed(_runChecks, CombatLog.MarkNow(BB));
            return (closed == null ? Refusal.None : Refusal.Check, closed);
        }

        /// <summary>
        /// Whether this step finishes without help. False for one that runs until something stops it, such as an orbit;
        /// it then warns where a sibling waits on it.
        /// </summary>
        public virtual bool EndsItself => true;

        /// <summary>Whether this step can fail by something other than running out of time.</summary>
        public virtual bool CanFailEarly => StartWhen.Count > 0 || RunWhile.Count > 0 || Cooldown > 0f;

        /// <summary>
        /// A step that never ends keeps a sibling waiting where a composite above it says so
        /// (<see cref="Composites.CompositeTask.DescribeStarvationBy"/>). A time limit on the way up ends it, when it
        /// ends it with the answer the siblings wait for.
        /// </summary>
        private string? NeverEndingWarning()
        {
            if (EndsItself) { return null; }
            if (HasTimeLimit) { return TimeUpWarning(); }

            var canStop = RunWhile.Count > 0;
            var onlyTimeEndsIt = true;
            for (var branch = this; branch.GetParent() is BehaviorTask parent; branch = parent)
            {
                onlyTimeEndsIt &= parent is Composites.CompositeTask holder && !holder.SucceedsWithout(branch);
                if (parent.HasTimeLimit) { return onlyTimeEndsIt ? parent.TimeUpWarning() : null; }
                if (parent is Composites.CompositeTask composite && composite.DescribeStarvationBy(branch, canStop) is { } where)
                {
                    return $"This step never ends itself and sits in {where}. Add a Time Limit to it or to a step above it. Under a selector, a Run While check also ends it.";
                }
                canStop |= parent.RunWhile.Count > 0;
            }
            return null;
        }

        private string? TimeUpWarning()
        {
            for (var branch = this; branch.GetParent() is Composites.CompositeTask composite; branch = composite)
            {
                if (composite.TimeUpResultFor(branch) is { } needed)
                {
                    return needed == WhenTimeIsUp
                        ? null
                        : $"Only its Time Limit ends '{Name}', and with When Time Is Up on {WhenTimeIsUp} the steps "
                            + $"after '{branch.Name}' never run. Set it to {needed}.";
                }
                if (composite.HasTimeLimit || composite.SucceedsWithout(branch)) { return null; }
            }
            return null;
        }

        public override string[] _GetConfigurationWarnings()
        {
            var warnings = new List<string>();
            foreach (var child in GetChildren())
            {
                if (child is not BehaviorTask)
                {
                    warnings.Add($"Child '{child.Name}' is not a BehaviorTask. All children must derive from BehaviorTask.");
                }
            }
            for (var i = 0; i < RunWhile.Count; i++)
            {
                if (RunWhile[i] is not { IsOneShot: true } used) { continue; }
                warnings.Add($"{ConfigWarnings.SlotPath(this, nameof(RunWhile), i, used)}: it is used up when the step "
                    + "starts, so here it stops the step at once. Move it to Start When.");
            }
            if (NeverEndingWarning() is { } neverEnding) { warnings.Add(neverEnding); }
            if (RandomExtra > 0f && !HasTimeLimit)
            {
                warnings.Add("Random Extra does nothing without a Time Limit.");
            }
            warnings.AddRange(ConfigWarnings.SetupFaults(this));
            return warnings.ToArray();
        }
    }
