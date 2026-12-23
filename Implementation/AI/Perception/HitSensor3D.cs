namespace Jmodot.Implementation.AI.Perception;

using System;
using System.Collections.Generic;
using AI.BB;
using Core.AI.BB;
using Core.AI.Perception;
using Core.Combat;
using Core.Components;
using Core.Shared.Attributes;
using Shared;
using Strategies;
using Combat;

/// <summary>
/// A hit taken is a sense: it tells the perception manager the spot the attacker stood in when it landed, once,
/// as a memory that is already fading. Hits on a body member count when the body graph says they are the entity's
/// own. Damage that skips a hurtbox (status ticks, ground patches) is not sensed.
/// </summary>
/// <remarks>
/// Joins the blackboard's <see cref="AIPerceptionManager3D"/> by itself. An entity with no manager leaves the
/// sensor inert.
/// </remarks>
[GlobalClass, Tool]
public partial class HitSensor3D : Node, IAISensor3D, IComponent
{
    /// <summary>How the remembered spot fades, unless the attacker's identity authors its own.</summary>
    [Export, RequiredExport] private MemoryDecayStrategy _decayStrategy = null!;

    private Node3D? _agent;
    private AIPerceptionManager3D? _manager;
    private HurtboxComponent3D? _hurtbox;
    private readonly List<IEntityBodyGraph> _graphs = new();
    private readonly HashSet<HurtboxComponent3D> _memberHurtboxes = new();

    public event Action<IAISensor3D, Percept3D>? PerceptUpdated;

    public bool IsInitialized { get; private set; }

    public event Action Initialized = delegate { };

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { return; }
        this.ValidateRequiredExports();
    }

    public override string[] _GetConfigurationWarnings() =>
        _decayStrategy == null
            ? new[] { "Set Decay Strategy: without it a hit leaves no remembered spot." }
            : Array.Empty<string>();

    public bool Initialize(IBlackboard bb)
    {
        bb.TryGet(BBDataSig.HurtboxComponent, out _hurtbox);
        bb.TryGet(BBDataSig.PerceptionComp, out _manager);
        bb.TryGet(BBDataSig.Agent, out _agent);

        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        if (_manager == null) { return; }

        _manager.AddSensor(this);
        if (_hurtbox == null)
        {
            JmoLogger.Warning(this, "No hurtbox on the blackboard — hits on this entity tell it nothing.");
            return;
        }

        this.BindWhileInTree<HurtboxComponent3D, Action<IAttackPayload, HitContext>>(_hurtbox, OnHit,
            static (hurtbox, handler) => hurtbox.OnHitReceived += handler,
            static (hurtbox, handler) => hurtbox.OnHitReceived -= handler);

        if (_agent == null) { return; }
        foreach (var graph in _agent.GetChildrenOfInterface<IEntityBodyGraph>())
        {
            if (!graph.MemberHitsAreOwn || _graphs.Contains(graph)) { continue; }
            _graphs.Add(graph);
            this.BindWhileInTree<IEntityBodyGraph, Action>(graph, RebindMemberHurtboxes,
                static (source, handler) => source.BodyGraphChanged += handler,
                static (source, handler) => source.BodyGraphChanged -= handler);
        }

        RebindMemberHurtboxes();
    }

    // Member hurtboxes come and go with the body, so they are not tree bindings, which never drop a live source.
    public override void _EnterTree()
    {
        if (IsNodeReady()) { RebindMemberHurtboxes(); }
    }

    public override void _ExitTree() => UnbindMemberHurtboxes(keep: null);

    public Node GetUnderlyingNode() => this;

    private void RebindMemberHurtboxes()
    {
        var wanted = new HashSet<HurtboxComponent3D>();
        foreach (var graph in _graphs)
        {
            foreach (var node in graph.BodyGraphNodes)
            {
                if (node.IsValid()
                    && node.TryGetFirstChildOfType<HurtboxComponent3D>(out var member, includeSubChildren: true)
                    && member != null && member != _hurtbox)
                {
                    wanted.Add(member);
                }
            }
        }

        UnbindMemberHurtboxes(keep: wanted);
        foreach (var member in wanted)
        {
            if (_memberHurtboxes.Add(member)) { member.OnHitReceived += OnHit; }
        }
    }

    private void UnbindMemberHurtboxes(HashSet<HurtboxComponent3D>? keep)
    {
        _memberHurtboxes.RemoveWhere(member =>
        {
            if (keep != null && keep.Contains(member)) { return false; }
            if (member.IsValid()) { member.OnHitReceived -= OnHit; }
            return true;
        });
    }

    private void OnHit(IAttackPayload payload, HitContext context)
    {
        if (context.Attacker is not Node3D attacker || !attacker.IsValid() || !attacker.IsInsideTree()) { return; }
        if (IsOwnBody(attacker)) { return; }
        if (!SensorIdentity.TryResolve(attacker, out var identifiable) || identifiable?.GetIdentity() is not { } identity)
        {
            return;
        }

        var decay = identity.ResolvePerceptionDecay() ?? _decayStrategy;
        var spot = attacker.GlobalPosition;
        // Seen, then lost at once: the manager keeps the pair as a remembered spot that fades on its own clock.
        PerceptUpdated?.Invoke(this, new Percept3D(attacker, spot, Vector3.Zero, identity, 1f, decay));
        PerceptUpdated?.Invoke(this, new Percept3D(attacker, spot, Vector3.Zero, identity, 0f, decay));
    }

    private bool IsOwnBody(Node node)
    {
        if (IsPartOf(node, _agent)) { return true; }
        foreach (var graph in _graphs)
        {
            foreach (var member in graph.BodyGraphNodes)
            {
                if (member.IsValid() && IsPartOf(node, member)) { return true; }
            }
        }

        return false;
    }

    private static bool IsPartOf(Node node, Node? body) => body != null && (node == body || body.IsAncestorOf(node));

    #region Test Helpers
#if TOOLS
    internal void SetDecayStrategy(MemoryDecayStrategy strategy) => _decayStrategy = strategy;

    /// <summary>Delivers a hit as a bound hurtbox would, without a combatant behind it.</summary>
    internal void _TestDeliverHit(HitContext context) => OnHit(null!, context);
#endif
    #endregion
}
