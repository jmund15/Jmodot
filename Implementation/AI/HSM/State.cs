namespace Jmodot.Implementation.AI.HSM;

using System;
using System.Linq;
using BB;
using Core.AI.BB;
using Core.Shared;
using Core.AI.BehaviorTree;
using Core.AI.HSM;
using Core.Stats;

using Core.Movement.Quirks;
using Movement.Quirks;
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
    /// A list of potential transitions from this state. On each physics tick,
    /// the state checks these transitions in order and executes the first one whose conditions are met.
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

    /// <summary>True when some transition in <see cref="Routes"/> satisfies <paramref name="predicate"/>.</summary>
    public bool HasRoute(Func<StateTransition, bool> predicate) => Routes.Any(predicate);

    protected List<StateTransition> UniqueTransitions { get; private set; } = new();
    private Jmodot.Core.Combat.CombatLogMark _entryMark;
    private Dictionary<StateTransition, State> _resolvedTransitions = new();

    /// <summary>
    /// Optional stat context applied while this state is active.
    /// Modifiers defined on the context are applied on enter and removed on exit.
    /// </summary>
    [Export] protected StatContext? ActiveStatContext;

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
    [Export] public StringName? FaceTargetKey { get; private set; }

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

    public IBlackboard BB { get; protected set; }
    public Node Agent { get; protected set; }
    public bool IsInitialized { get; protected set; }
    public bool IsActive { get; protected set; }

    /// <summary>
    /// The transition currently being evaluated. Set before EmitSignal, cleared after.
    /// Used by CompoundState to call OnTransitionCommitted on conditions after a successful commit.
    /// Relies on Godot signals being synchronous — the handler runs inline before this is cleared.
    /// </summary>
    internal StateTransition? ActiveTransition { get; set; }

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

        // OLD
        // manually deep duplicate every transition (and therefore condition)
        // otherwise instantiated scenes will share the same resource, which will cripple transition logic
        // transition.ResourceLocalToScene = true;
        // foreach (var condition in transition.Conditions)
        // {
        //     condition.ResourceLocalToScene = true;
        // }
        //var dupedTransition = (StateTransition)transition.DuplicateDeep(Resource.DeepDuplicateMode.Internal); // TODO: ensure this is the correct duplicate mode! may need 'All'
        // foreach (var condition in dupedTransition.Conditions.Where(c => c.IsValid()))
        // {
        //     condition.Init(agent, bb);
        // }
        // UniqueTransitions.Add(dupedTransition!);

        // --- IMPORTANT ---
        // Transitions are now stateless resources, so we don't need to duplicate them.
        // We just add them to the UniqueTransitions list (or just use Transitions directly if UniqueTransitions is redundant).
        // For now, let's populate UniqueTransitions to keep the rest of the code working.
        foreach (var transition in Transitions.Where(t => t.IsValid()))
        {
            UniqueTransitions.Add(transition);
        }

        if (UniqueTransitions.Count < Transitions.Count)
        {
            JmoLogger.Error(this, $"State '{Name}' has an empty Transitions slot; that move can never happen.");
        }

        foreach (var t in UniqueTransitions)
        {
            var target = GetNodeOrNull<State>(t.TargetStatePath);
            if (target != null)
            {
                _resolvedTransitions[t] = target;
            }
            else
            {
                JmoLogger.Error(this, $"Transition '{t.ResourceName}'s NodePath {t.TargetStatePath}) was not found!");
            }
        }

        _statContextRegistration.Resolve(BB, ActiveStatContext);
        _quirkRegistration.Resolve(BB, MovementQuirks, this);

        OnInit();

        IsInitialized = true;
    }

    /// <summary>
    /// Template Method: Enters the state. Do not override. Override OnEnter for custom logic.
    /// </summary>
    public void Enter()
    {
        _entryMark = BB != null && BB.TryGet<Jmodot.Core.Combat.CombatLog>(BBDataSig.CombatLog, out var log) && log != null
            ? log.Mark() : Jmodot.Core.Combat.CombatLogMark.Origin;
        _statContextRegistration.Apply();
        _quirkRegistration.Register();

        OnEnter();
        IsActive = true;
    }

    /// <summary>
    /// Template Method: Exits the state. Do not override. Override OnExit for custom logic.
    /// </summary>
    public void Exit()
    {
        IsActive = false;

        _statContextRegistration.Remove();
        _quirkRegistration.Release();

        OnExit();
    }

    /// <summary>
    /// Template Method: Per-frame processing. Do not override. Override OnProcessFrame for presentation logic; transitions are checked on the physics tick.
    /// </summary>
    public void ProcessFrame(float delta)
    {
        OnProcessFrame(delta);
    }

    /// <summary>
    /// Template Method: Per-physics-frame processing. Do not override. Override OnProcessPhysics for custom logic; transitions are checked after this hook on the physics tick.
    /// </summary>
    public void ProcessPhysics(float delta)
    {
        OnProcessPhysics(delta);
        if (IsActive)
        {
            CheckTransitions();
        }
    }

    // DEPRECATED
    // /// <summary>
    // /// Template Method: Handles input. Do not override. Override OnHandleInput for custom logic.
    // /// </summary>
    // public void HandleInput(InputEvent @event)
    // {
    //     OnHandleInput(@event);
    // }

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
    /// Checks if this state can be exited. Override to implement custom transition guards.
    /// </summary>
    /// <param name="newState"></param>
    public virtual bool CanExit(State newState)
    {
        return true;
    }

    /// <summary>
    /// Asks the exported transitions in order and stops at the first one that is made. A move the running
    /// state refuses is passed over, so an urgent move behind it is still asked on the same tick.
    /// </summary>
    private void CheckTransitions()
    {
        foreach (var transition in UniqueTransitions)
        {
            if (!transition.IsValid())
            {
                continue;
            }

            // A transition with an empty path is invalid.
            if (transition.TargetStatePath == null || transition.TargetStatePath.IsEmpty)
            {
                continue;
            }

            // A transition with no conditions is not checked automatically.
            // It must be triggered manually by emitting the TransitionState signal from state logic.
            if (transition.Conditions.Count == 0)
            {
                continue;
            }

            bool conditionsMet = transition.AreConditionsMet(Agent, BB, _entryMark);

            if (conditionsMet && _resolvedTransitions.TryGetValue(transition, out State targetState))
            {
                if (!targetState.IsValid())
                {
                    JmoLogger.Error(this, $"Transition condition met, but NodePath '{transition.TargetStatePath}' did not resolve to a valid State node.");
                    continue;
                }

                // Store the active transition so CompoundState can call OnTransitionCommitted
                // on its conditions after a successful commit. Cleared after EmitSignal returns
                // (Godot signals are synchronous — handler runs inline).
                ActiveTransition = transition;
                MoveCommitted = false;
                EmitSignal(SignalName.TransitionState, this, targetState, transition.Urgent, transition.CanPropagateUp);
                ActiveTransition = null;
                if (MoveCommitted) { return; }
            }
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
#endif
    #endregion

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        warnings.AddRange(ConfigWarnings.QuirkSlotWarnings(MovementQuirks));

        if (FaceTarget != FaceTargetMode.Face && FaceTargetKey != null && !FaceTargetKey.IsEmpty)
        {
            warnings.Add("Face Target Key is ignored unless Face Target is Face.");
        }
        if (FaceTarget == FaceTargetMode.Face)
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

        for (int i = 0; i < Transitions.Count; i++)
        {
            var transition = Transitions[i];
            if (transition == null)
            {
                warnings.Add($"Transition at index {i} is not assigned.");
                continue;
            }

            // Conditions are Resources, and Godot never calls _GetConfigurationWarnings on a
            // Resource, so this node lends them its own rung. Matched on the interface rather than
            // a concrete condition type: a type test here would silently skip every sibling
            // condition that later needs validation. Placed ahead of the path checks because those
            // `continue` out, and a transition with a bad path still has authorable conditions.
            // Prefixed with the transition's identity: a state can hold several transitions and several
            // conditions each, so an unattributed "'BB Signature' cannot be empty." does not tell the
            // author which resource to open.
            warnings.AddRange(ConfigWarnings.ResourceSlotWarnings("Conditions", transition.Conditions)
                .Select(w => $"Transition '{transition.ResourceName}' (index {i}): {w}"));

            var path = transition.TargetStatePath;
            if (path == null || path.IsEmpty)
            {
                // This is already warned about in the resource, but good to have here too.
                warnings.Add($"Transition '{transition.ResourceName}' (index {i}) has no TargetStatePath assigned.");
                continue;
            }

            // The State node, unlike the resource, has a scene context and can validate the path.
            if (!HasNode(path))
            {
                warnings.Add($"Transition '{transition.ResourceName}' (index {i}) has an invalid TargetStatePath: '{path}'. The node was not found.");
            }
            else if (GetNode(path) is not State)
            {
                warnings.Add($"Transition '{transition.ResourceName}' (index {i}) points to a node ('{path}') that is not a valid State.");
            }
            else if (!IsCommittableTarget(GetNode(path), transition.CanPropagateUp))
            {
                warnings.Add(transition.CanPropagateUp
                    ? $"Transition '{transition.ResourceName}' (index {i}) targets '{path}', which no ancestor " +
                      "CompoundState holds as a direct child. CanPropagateUp forwards the transition upward, but " +
                      "some ancestor must own the target to commit it, so this one is rejected at the frame it fires."
                    : $"Transition '{transition.ResourceName}' (index {i}) targets '{path}', which is not a sibling of " +
                      "this state. A transition commits on the parent CompoundState, which can only move between its own " +
                      "children, so this one is rejected at the frame it fires. Retarget it or set CanPropagateUp.");
            }
        }

        warnings.AddRange(ConfigWarnings.RequiredExports(this));
        return warnings.ToArray();
    }

    /// <summary>
    /// Whether a transition to <paramref name="target"/> can ever commit from this state. A transition
    /// commits on a CompoundState that owns the target as a direct child: the immediate parent when the
    /// transition does not propagate, or any ancestor of it when it does.
    /// </summary>
    private bool IsCommittableTarget(Node target, bool canPropagateUp)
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
