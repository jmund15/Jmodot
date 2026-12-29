namespace Jmodot.Implementation.AI.HSM;

using System;
using System.Linq;
using BB;
using Core.AI.BB;
using Core.Shared;
using Core.Shared.Attributes;
using Core.AI.BehaviorTree;
using Core.AI.HSM;
using Core.Stats;

using Core.Actors;
using Core.Movement.Quirks;
using Core.Movement.Strategies;
using Movement.Quirks;
using Movement.Strategies;
using Stats;

using GColl = Godot.Collections;
using System.Collections.Generic;
using Shared;
using Shared.GodotExceptions;

/// <summary>
/// The abstract base class for all states in the Hierarchical State Machine.
/// It manages the core lifecycle, blackboard interactions, and the new declarative transition system.
/// </summary>
[GlobalClass, Tool]
public partial class State : Node, IState
{
    [Signal]
    public delegate void TransitionStateEventHandler(State oldState, State newState, bool urgent = false, bool canPropagateUp = false);

    // Explicit interface implementation for events
    event TransitionStateEventHandler IState.TransitionState
    {
        add => TransitionState += value;
        remove => TransitionState -= value;
    }

    /// <summary>
    /// When this state takes over from its siblings. The first rule that passes wins. Siblings higher in the scene
    /// tree are asked first.
    /// </summary>
    [Export] public GColl.Array<StateEntryRule> EntryRules { get; private set; } = new();

    /// <summary>
    /// How hard it is to break into this state. Open: any rule. Steady: Strong and Unstoppable rules. Locked:
    /// Unstoppable rules only. Final: nothing. A status such as freeze still lands on the body, and takes over once
    /// a lower guard lets it.
    /// </summary>
    [Export] public StateGuard Guard { get; private set; }

    /// <summary>What can interrupt this state, worked out from the entry rules around it and its Guard.</summary>
    [Export(PropertyHint.MultilineText)]
    public string Takeovers { get => StateMoves.Describe(this); private set { } }

    /// <summary>
    /// Moves only this state makes, asked in order after the entry rules of its siblings. The first one whose
    /// conditions pass happens.
    /// </summary>
    [Export]
    protected GColl.Array<StateTransition> Transitions { get; private set; } = new();

    /// <summary>
    /// Read-only view of the authored transitions that can fire: assigned and naming a target state.
    /// An unassigned slot or an empty target path is excluded; <see cref="_GetConfigurationWarnings"/>
    /// reports those.
    /// </summary>
    public IEnumerable<StateTransition> Routes
        => Transitions.Where(t => t != null && t.TargetStatePath != null && !t.TargetStatePath.IsEmpty);

    /// <summary>
    /// True when a rule that can move the machine out of this state satisfies <paramref name="predicate"/>: one of
    /// <see cref="Routes"/>, or an entry rule of another state that beats the guard.
    /// </summary>
    public bool HasRoute(Func<MoveRule, bool> predicate)
        => Routes.Any(predicate)
           || StateMoves.EntriesAgainstGuard(this).Any(entry => entry.Beats && entry.Move.Target != this && predicate(entry.Move.Rule));

    /// <summary>
    /// The highest guard among this state and the states active inside it, read now. An entry rule takes over when
    /// its strength is above it.
    /// </summary>
    public StateGuard GuardInForce => StateMoves.Higher(Guard, InnerGuard);

    /// <summary>The highest guard among the states active inside this one.</summary>
    protected virtual StateGuard InnerGuard => StateGuard.Open;

    /// <summary>
    /// The moment what this state does shows, for a sound or an effect to go with it (see <see cref="StateCue"/>). A
    /// state raises it once as it is entered; one with moments of its own, such as each swing of a melee attack, raises
    /// it at those instead.
    /// </summary>
    public event Action Cued = delegate { };

    private List<StateMove> _moves = new();
    private bool _entering;
    private bool _awaitsSettle;
    private bool _loggedNoNext;
    private (State? Next, bool Urgent)? _waitingFinish;
    private readonly HashSet<MoveRule> _loggedStops = new();
    private Jmodot.Core.Combat.CombatLogMark _entryMark;

    /// <summary>
    /// Optional stat context applied while this state is active.
    /// Modifiers defined on the context are applied on enter and removed on exit.
    /// </summary>
    [Export] protected StatContext? ActiveStatContext;

    /// <summary>How the body moves while this state runs. Empty keeps the way it moves otherwise.</summary>
    [ExportGroup("Movement Override")]
    [Export] public BaseMovementStrategy3D? MovementStrategyOverride { get; private set; }

    /// <summary>How a 2D body moves while this state runs. Empty keeps the way it moves otherwise.</summary>
    [Export] public BaseMovementStrategy2D? MovementStrategyOverride2D { get; private set; }

    /// <summary>
    /// Whether this state takes the movement processor's one strategy-override slot. A step below it that also takes
    /// the slot is refused, which <see cref="MovementOverrideNesting"/> warns about.
    /// </summary>
    public bool ClaimsMovementOverride
        => OffersMovementOverride && (MovementStrategyOverride != null || MovementStrategyOverride2D != null);

    /// <summary>
    /// False on a state that moves the body in a way of its own, so the inspector hides
    /// <see cref="MovementStrategyOverride"/> and <see cref="MovementStrategyOverride2D"/>.
    /// </summary>
    protected virtual bool OffersMovementOverride => true;

    /// <summary>
    /// The strategy this state holds from enter to exit; null holds none. Asked once per entry, before
    /// <see cref="OnEnter"/>, so nothing the state starts there can take the slot first, and again by
    /// <see cref="ReclaimMovement"/>.
    /// </summary>
    protected virtual BaseMovementStrategy3D? PickMovementStrategy()
        => OffersMovementOverride ? MovementStrategyOverride : null;

    /// <summary>The 2D form of <see cref="PickMovementStrategy"/>.</summary>
    protected virtual BaseMovementStrategy2D? PickMovementStrategy2D()
        => OffersMovementOverride ? MovementStrategyOverride2D : null;

    /// <summary>
    /// Movement quirks active over this state's subtree. Invalid entries appear as configuration
    /// warnings. Registration is refcounted, so shared quirks survive until every holder releases them.
    /// </summary>
    [ExportGroup("Movement Quirks")]
    [Export] protected GColl.Array<MovementQuirk3D> MovementQuirks { get; private set; } = new();

    /// <summary>
    /// Face the live target while fallback animation owns the body. Inherit defers to the nearest
    /// ancestor that sets Face or Don't Face (no facing if none does); Face turns facing on here;
    /// Don't Face turns it off here, even under an ancestor that faces. Default Inherit.
    /// </summary>
    [ExportGroup("Facing")]
    [Export] public FaceTargetMode FaceTarget { get; private set; }

    /// <summary>Optional target-memory key override. Empty means the primary target; ignored unless Face Target is Face.</summary>
    [Export, BBKey] public StringName? FaceTargetKey { get; private set; }

    /// <summary>This state's own facing key; null unless Face Target is Face.</summary>
    public StringName? ResolvedFaceTargetKey => FaceTarget != FaceTargetMode.Face ? null
        : FaceTargetKey != null && !FaceTargetKey.IsEmpty ? FaceTargetKey : BBDataSig.PrimaryTargetMemory;

    /// <summary>The facing key of the innermost state that sets Face or Don't Face, walking this state and then its ancestors; null for Don't Face or when none sets it.</summary>
    public StringName? FindFaceTargetKey()
    {
        for (var state = this; state != null; state = state.GetParent() as State)
        {
            if (state.FaceTarget == FaceTargetMode.DontFace) { return null; }
            var key = state.ResolvedFaceTargetKey;
            if (key != null) { return key; }
        }
        return null;
    }

    private MovementQuirkRegistration _quirkRegistration;
    private StatContextRegistration _statContextRegistration;
    private IMovementProcessor3D? _claimedProcessor;
    private IMovementProcessor2D? _claimedProcessor2D;
    private StringName? _movementClaimKey;
    private StringName MovementClaimKey => _movementClaimKey ??= OwnedSlot.KeyFor(this);

    // Init fills both, and a state does nothing before it.
    public IBlackboard BB { get; protected set; } = null!;
    public Node Agent { get; protected set; } = null!;
    public bool IsInitialized { get; protected set; }
    public bool IsActive { get; protected set; }

    /// <summary>
    /// The rule of the move being asked for. Set before EmitSignal, cleared after.
    /// Used by CompoundState to call OnUsed on its conditions once the move is made.
    /// Relies on Godot signals being synchronous — the handler runs inline before this is cleared.
    /// </summary>
    internal MoveRule? ActiveRule { get; set; }

    /// <summary>
    /// Whether the move this state asked for last was made. The compound that makes the move sets it, and each
    /// compound that handed the move up copies it down. <see cref="IsActive"/> cannot answer this: a state that
    /// restarted itself is active again.
    /// </summary>
    internal bool MoveCommitted { get; set; }

    public void Init(Node agent, IBlackboard bb)
    {
        Agent = agent;
        BB = bb;

        ReportUnusableRules();
        for (var i = 0; i < Transitions.Count; i++) { ValidateMove(Transitions[i], $"Transitions[{i}]"); }
        for (var i = 0; i < EntryRules.Count; i++) { ValidateMove(EntryRules[i], $"Entry Rules[{i}]"); }
        _moves = StateMoves.For(this);

        _statContextRegistration.Resolve(BB, ActiveStatContext);
        _quirkRegistration.Resolve(BB, MovementQuirks, this);
        RequireProcessorForOverride();

        OnInit();

        IsInitialized = true;
    }

    /// <summary>
    /// Template Method: Enters the state. Do not override. Override OnEnter for custom logic.
    /// </summary>
    public void Enter()
    {
        _entryMark = Jmodot.Core.Combat.CombatLog.MarkNow(BB);
        _loggedStops.Clear();
        _loggedNoNext = false;
        _waitingFinish = null;
        _awaitsSettle = false;
        _statContextRegistration.Apply();
        _quirkRegistration.Register();
        ClaimMovement();

        _entering = true;
        try { OnEnter(); }
        finally { _entering = false; }
        IsActive = true;
        if (CuesOnEnter) { RaiseCue(); }
    }

    /// <summary>
    /// Template Method: Exits the state. Do not override. Override OnExit for custom logic.
    /// </summary>
    public void Exit()
    {
        IsActive = false;
        _waitingFinish = null;

        _statContextRegistration.Remove();
        _quirkRegistration.Release();
        ReleaseMovement();

        OnExit();
    }

    /// <summary>
    /// Template Method: Per-frame processing. Do not override. Override OnProcessFrame for presentation logic; transitions are checked on the physics tick.
    /// </summary>
    public void ProcessFrame(float delta)
    {
        if (_waitingFinish != null) { return; }

        OnProcessFrame(delta);
    }

    /// <summary>
    /// Template Method: Per-physics-frame processing, called on the state at the top of a machine. Do not override.
    /// Every active state runs <see cref="OnProcessPhysics"/> and asks its moves; then each one still running that was
    /// not entered on this tick runs <see cref="OnSettled"/>.
    /// </summary>
    public void ProcessPhysics(float delta)
    {
        Advance(delta);
        Settle(delta);
    }

    /// <summary>The first half of a tick: this state's own work and its moves.</summary>
    internal void Advance(float delta)
    {
        _awaitsSettle = true;
        if (_waitingFinish is { } end)
        {
            Finish(end.Next, end.Urgent);
            if (MoveCommitted || !IsActive) { return; }
        }

        OnProcessPhysics(delta);
        if (IsActive && !AskMoves())
        {
            CheckFinished();
        }
    }

    /// <summary>
    /// The second half of a tick, run once every state around this one has asked its moves. A state that was left or
    /// entered since its first half gets none.
    /// </summary>
    internal virtual void Settle(float delta)
    {
        if (!_awaitsSettle || !IsActive) { return; }

        _awaitsSettle = false;
        OnSettled(delta);
    }

    /// <summary>
    /// Ends this state: it goes to <paramref name="next"/>, or to the start state of its compound when
    /// <paramref name="next"/> is empty. A target outside the compound is handed up. A refused end leaves the state
    /// running, so call it again on a later tick. Called from <see cref="OnEnter"/>, it waits for the first physics
    /// tick, because a state cannot leave before it has fully entered.
    /// </summary>
    /// <param name="next">Where to go. Empty means the compound's <see cref="CompoundState.StartState"/>.</param>
    /// <param name="urgent">Leave even when <see cref="CanExit"/> refuses.</param>
    protected void Finish(State? next = null, bool urgent = false)
    {
        if (_entering)
        {
            _waitingFinish = (next, urgent);
            return;
        }

        MoveCommitted = false;
        var target = next.IsValid() ? next : (GetParent() as CompoundState)?.StartState;
        if (target == null)
        {
            if (!_loggedNoNext) { JmoLogger.Error(this, $"'{Name}' is done but has no next state, and nothing around it names a start state."); }
            _loggedNoNext = true;
            return;
        }

        EmitSignal(SignalName.TransitionState, this, target, urgent, true);
    }

    /// <summary>
    /// Asked on each physics tick on which no move was made, after every rule and transition. A state that ends
    /// itself on a fact an interrupt can share a tick with calls <see cref="Finish"/> here, so the interrupt wins.
    /// </summary>
    protected virtual void CheckFinished()
    {
    }

    // DEPRECATED
    // /// <summary>
    // /// Template Method: Handles input. Do not override. Override OnHandleInput for custom logic.
    // /// </summary>
    // public void HandleInput(InputEvent @event)
    // {
    //     OnHandleInput(@event);
    // }

    private void RequireProcessorForOverride()
    {
        if (!ClaimsMovementOverride) { return; }
        if (MovementStrategyOverride != null
            && (!BB.TryGet<IMovementProcessor3D>(BBDataSig.MovementProcessor, out var processor) || processor == null))
        {
            throw new NodeConfigurationException(
                $"'{Name}' sets a Movement Strategy Override, but this entity has no movement processor to hold it.", this);
        }
        if (MovementStrategyOverride2D != null
            && (!BB.TryGet<IMovementProcessor2D>(BBDataSig.MovementProcessor, out var processor2D) || processor2D == null))
        {
            throw new NodeConfigurationException(
                $"'{Name}' sets a Movement Strategy Override 2D, but this entity has no 2D movement processor to hold it.", this);
        }
    }

    private void ClaimMovement()
    {
        ClaimMovement2D();
        if (PickMovementStrategy() is not { } strategy) { return; }
        if (!BB.TryGet(BBDataSig.MovementProcessor, out _claimedProcessor) || _claimedProcessor == null)
        {
            JmoLogger.Error(this, $"'{Name}' cannot change how the body moves: this entity has no movement processor.");
            return;
        }
        _claimedProcessor.TryClaimStrategyOverride(MovementClaimKey, (IMovementStrategy3D)strategy);
    }

    private void ClaimMovement2D()
    {
        if (PickMovementStrategy2D() is not { } strategy) { return; }
        if (!BB.TryGet(BBDataSig.MovementProcessor, out _claimedProcessor2D) || _claimedProcessor2D == null)
        {
            JmoLogger.Error(this, $"'{Name}' cannot change how the body moves: this entity has no 2D movement processor.");
            return;
        }
        _claimedProcessor2D.TryClaimStrategyOverride(MovementClaimKey, strategy);
    }

    /// <summary>
    /// Gives back the movement override and asks <see cref="PickMovementStrategy"/> and
    /// <see cref="PickMovementStrategy2D"/> again, for a state whose choice changes while it runs.
    /// </summary>
    protected void ReclaimMovement()
    {
        ReleaseMovement();
        ClaimMovement();
    }

    // Released on the processor that was claimed, because the blackboard may name another by now, or a freed one.
    private void ReleaseMovement()
    {
        if (_claimedProcessor != null && !NodeExts.IsFreed(_claimedProcessor))
        {
            _claimedProcessor.ReleaseStrategyOverride(MovementClaimKey);
        }
        _claimedProcessor = null;
        _claimedProcessor2D?.ReleaseStrategyOverride(MovementClaimKey);
        _claimedProcessor2D = null;
    }

    /// <summary>
    /// Whether entering raises <see cref="Cued"/>. A state with moments of its own returns false and calls
    /// <see cref="RaiseCue"/> at each.
    /// </summary>
    protected virtual bool CuesOnEnter => true;

    /// <summary>Raises <see cref="Cued"/>.</summary>
    protected void RaiseCue() => Cued.Invoke();

    /// <summary>
    /// Hook for custom initialization logic. Called by Init().
    /// </summary>
    protected virtual void OnInit() { }

    /// <summary>
    /// Override to implement custom state entry logic.
    /// </summary>
    protected virtual void OnEnter()
    {
    }

    /// <summary>
    /// Override to implement custom state exit logic.
    /// </summary>
    protected virtual void OnExit()
    {
    }

    /// <summary>
    /// Override to implement custom per-frame logic.
    /// </summary>
    protected virtual void OnProcessFrame(float delta)
    {
    }

    /// <summary>
    /// Override to implement custom per-physics-frame logic.
    /// </summary>
    protected virtual void OnProcessPhysics(float delta)
    {
    }

    /// <summary>
    /// Override for work that must not happen on a tick that takes this state away, such as running a behavior tree.
    /// It starts on the tick after the state is entered.
    /// </summary>
    protected virtual void OnSettled(float delta)
    {
    }

    /// <summary>
    /// Checks if this state can be exited. Override to implement custom transition guards.
    /// </summary>
    /// <param name="newState"></param>
    public virtual bool CanExit(State newState)
    {
        return true;
    }

    /// <summary>
    /// Asks this state's moves in order and stops at the first one that is made. A move the running state refuses
    /// is passed over, so an urgent move behind it is still asked on the same tick.
    /// </summary>
    /// <returns>True when a move was made.</returns>
    private bool AskMoves()
    {
        foreach (var move in _moves)
        {
            var stopped = IsStoppedByGuard(move);
            if (stopped && _loggedStops.Contains(move.Rule)) { continue; }
            if (!move.Rule.AreConditionsMet(Agent, BB, _entryMark)) { continue; }

            if (stopped)
            {
                _loggedStops.Add(move.Rule);
                JmoLogger.Debug(this, $"[HSM] The guard of '{Name}' stops '{move.Target.Name}' from taking over.");
                continue;
            }

            if (!move.Target.IsValid())
            {
                JmoLogger.Error(this, $"'{Name}' cannot make a move: its target state was freed.");
                continue;
            }

            // The compound reads the rule while the signal runs, and Godot signals run their handlers inline.
            ActiveRule = move.Rule;
            MoveCommitted = false;
            EmitSignal(SignalName.TransitionState, this, move.Target, move.Rule.Urgent, move.Propagates);
            ActiveRule = null;
            if (MoveCommitted) { return true; }
        }
        return false;
    }

    private bool IsStoppedByGuard(in StateMove move)
        => move.Rule is StateEntryRule rule && !rule.Beats(move.Target == this ? InnerGuard : GuardInForce);

    private void ValidateMove(MoveRule move, string path)
    {
        if (move.IsValid()) { move.Validate(path, this, Agent); }
    }

    private void ReportUnusableRules()
    {
        if (Transitions.Any(t => !t.IsValid()))
        {
            JmoLogger.Error(this, $"State '{Name}' has an empty Transitions slot; that move can never happen.");
        }
        if (EntryRules.Any(rule => !rule.IsValid()))
        {
            JmoLogger.Error(this, $"State '{Name}' has an empty Entry Rules slot; that rule can never take over.");
        }
        foreach (var t in Transitions.Where(t => t.IsValid()))
        {
            if (t.TargetStatePath == null || t.TargetStatePath.IsEmpty || GetNodeOrNull<State>(t.TargetStatePath) == null)
            {
                JmoLogger.Error(this, $"Transition '{t.ResourceName}' of '{Name}' finds no state at '{t.TargetStatePath}'.");
            }
        }
    }

    public override void _ValidateProperty(GColl.Dictionary property)
    {
        var name = property["name"].AsStringName();
        var moverSlot = name == PropertyName.MovementStrategyOverride || name == PropertyName.MovementStrategyOverride2D;
        // A filled slot of the wrong kind stays shown, so that it can be emptied.
        if ((moverSlot && !OffersMovementOverride) || SlotsOfTheOtherKind().Any(slot => slot.Name == name && !slot.Filled))
        {
            property["usage"] = (long)PropertyUsageFlags.NoEditor;
        }
        if (name == PropertyName.Takeovers)
        {
            property["usage"] = (long)(PropertyUsageFlags.Editor | PropertyUsageFlags.ReadOnly | PropertyUsageFlags.ScriptVariable);
        }
    }

    // The slots a body of this scene's kind can never use. None where the scene is neither 2D nor 3D, such as a state
    // saved as a scene of its own.
    private IEnumerable<(StringName Name, bool Filled)> SlotsOfTheOtherKind()
    {
        // The nearest scene root that has a place in space: a saved state placed in a body takes the body's kind.
        var root = Owner;
        while (root != null && root is not (Node2D or Node3D)) { root = root.Owner; }

        if (root is Node2D)
        {
            yield return (PropertyName.MovementStrategyOverride, MovementStrategyOverride != null);
            yield return (PropertyName.MovementQuirks, MovementQuirks.Count > 0);
            yield return (PropertyName.FaceTarget, FaceTarget != FaceTargetMode.Inherit);
            yield return (PropertyName.FaceTargetKey, FaceTargetKey != null && !FaceTargetKey.IsEmpty);
        }
        else if (root is Node3D)
        {
            yield return (PropertyName.MovementStrategyOverride2D, MovementStrategyOverride2D != null);
        }
    }

    #region Test Helpers
#if TOOLS
    internal void AddMovementQuirk(MovementQuirk3D quirk)
    {
        MovementQuirks.Add(quirk);
        _quirkRegistration.Resolve(BB, MovementQuirks, this);
    }

    internal void SetFacingForTest(FaceTargetMode mode, StringName? key = null)
    {
        FaceTarget = mode;
        FaceTargetKey = key;
    }

    internal void SetMovementQuirksForTest(GColl.Array<MovementQuirk3D> quirks) => MovementQuirks = quirks;

    internal void _TestAddTransition(StateTransition transition) => Transitions.Add(transition);
    internal void _TestAddEntryRule(StateEntryRule rule) => EntryRules.Add(rule);
    internal void _TestSetGuard(StateGuard guard) => Guard = guard;

    /// <summary>Forgets every move, so only the test moves this state on. Call it after Init.</summary>
    internal void _TestClearMoves() => _moves.Clear();

    /// <summary>Test seam: of this state's own transitions, keeps only those to <paramref name="target"/>. Entry rules stay.</summary>
    internal void _TestKeepOnlyTransitionsTo(State target)
        => _moves.RemoveAll(move => move.Rule is StateTransition && move.Target != target);
    internal void SetMovementStrategyOverride(BaseMovementStrategy3D? strategy) => MovementStrategyOverride = strategy;
    internal void SetMovementStrategyOverride2D(BaseMovementStrategy2D? strategy) => MovementStrategyOverride2D = strategy;
#endif
    #endregion

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        var rootOfOpenPart = Owner == null && ConfigWarnings.IsPartOpenedAlone(this);

        if (FaceTarget != FaceTargetMode.Face && FaceTargetKey != null && !FaceTargetKey.IsEmpty)
        {
            warnings.Add("Face Target Key is ignored unless Face Target is Face.");
        }
        if (FaceTarget == FaceTargetMode.Face && !ConfigWarnings.IsPartOpenedAlone(this))
        {
            if (!ConfigWarnings.TryFindEntitySibling<Animation.AnimationClaimResolver>(this, out var resolver)
                || resolver == null)
            {
                warnings.Add("Face Target needs an AnimationClaimResolver on this entity with a fallback profile.");
            }
            else if (resolver.FallbackProfile == null)
            {
                warnings.Add("Face Target needs a fallback profile; this AnimationClaimResolver is arbitration-only.");
            }
        }

        if (EntryRules.Count > 0 && GetParent() is not CompoundState && !rootOfOpenPart)
        {
            warnings.Add("Entry Rules are never asked here: this state has no CompoundState parent, so there is no sibling to take over from.");
        }

        if (!StateMoves.CanBeEntered(this))
        {
            warnings.Add("Nothing leads to this state, so it never runs. Give it an Entry Rule, or point another state's transition at it.");
        }

        for (int i = 0; i < Transitions.Count; i++)
        {
            var transition = Transitions[i];
            if (transition == null) { continue; }

            var slot = ConfigWarnings.SlotPath(this, nameof(Transitions), i, transition);
            var path = transition.TargetStatePath;
            if (path == null || path.IsEmpty)
            {
                warnings.Add($"{slot} has no TargetStatePath assigned.");
                continue;
            }

            // The State node, unlike the resource, has a scene context and can validate the path.
            if (!HasNode(path))
            {
                if (rootOfOpenPart) { continue; }

                warnings.Add($"{slot} has an invalid TargetStatePath: '{path}'. The node was not found.");
            }
            else if (GetNode(path) is not State)
            {
                warnings.Add($"{slot} points to a node ('{path}') that is not a valid State.");
            }
            else if (!IsCommittableTarget(GetNode(path), transition.CanPropagateUp))
            {
                warnings.Add(transition.CanPropagateUp
                    ? $"{slot} targets '{path}', which no ancestor " +
                      "CompoundState holds as a direct child. CanPropagateUp forwards the transition upward, but " +
                      "some ancestor must own the target to commit it, so this one is rejected at the frame it fires."
                    : $"{slot} targets '{path}', which is not a sibling of " +
                      "this state. A transition commits on the parent CompoundState, which can only move between its own " +
                      "children, so this one is rejected at the frame it fires. Retarget it or set CanPropagateUp.");
            }
        }

        warnings.AddRange(SlotsOfTheOtherKind().Where(slot => slot.Filled)
            .Select(slot => $"'{slot.Name.ToString().Capitalize()}' does not work on this scene's kind of body. Empty it."));
        warnings.AddRange(ConfigWarnings.SetupFaults(this));
        return warnings.ToArray();
    }

    /// <summary>
    /// Whether a transition to <paramref name="target"/> can ever commit from this state. A transition
    /// commits on a CompoundState that owns the target as a direct child: the immediate parent when the
    /// transition does not propagate, or any ancestor of it when it does.
    /// </summary>
    protected bool IsCommittableTarget(Node target, bool canPropagateUp)
    {
        var owner = target.GetParent();
        if (owner == GetParent()) { return true; }
        if (!canPropagateUp || owner is not CompoundState) { return false; }

        for (var ancestor = GetParent(); ancestor != null; ancestor = ancestor.GetParent())
        {
            if (ancestor == owner) { return true; }
        }

        return false;
    }
}
