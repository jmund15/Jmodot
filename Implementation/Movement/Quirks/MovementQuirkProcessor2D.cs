namespace Jmodot.Implementation.Movement.Quirks;

using System.Collections.Generic;
using System.Linq;
using Core.Actors;
using Core.AI.BB;
using Core.Movement.Quirks;
using Core.Shared;
using Shared;
using GColl = Godot.Collections;

/// <summary>
/// 2D mirror of <see cref="MovementQuirkProcessor3D" /> — see that type for the registry contract.
/// </summary>
[GlobalClass]
public partial class MovementQuirkProcessor2D : Node
{
    /// <summary>Always-on quirks for this entity, active for its whole life.</summary>
    [Export] private GColl.Array<MovementQuirk2D> _quirks = new();

    private readonly List<MovementQuirk2D> _runtimeQuirks = new();
    private readonly Dictionary<MovementQuirk2D, int> _refCounts = new();
    private readonly Dictionary<MovementQuirk2D, MovementQuirkRuntime> _runtimes = new();

    private IBlackboard? _bb;
    private IMovementProcessor2D _movement = null!;
    private IRng? _rng;
    private bool _warnedNoSeed;

    /// <summary>
    /// Exported quirks followed by runtime-registered ones, in insertion order. Impulses sum, so
    /// order does not change the outcome.
    /// </summary>
    public IReadOnlyList<MovementQuirk2D> ActiveQuirks { get; private set; } = new List<MovementQuirk2D>();

    /// <summary>
    /// Wires the processor. Registrations made before the first call are kept; calling it
    /// again starts a new life and drops them.
    /// </summary>
    public void Initialize(IBlackboard? bb, IMovementProcessor2D movement, IRng? rngOverride = null)
    {
        bool rewiring = _movement != null;
        _bb = bb;
        _movement = movement;
        _rng = rngOverride;

        if (rewiring)
        {
            _runtimeQuirks.Clear();
            _refCounts.Clear();
        }
        _runtimes.Clear();

        var rng = ResolveRng();
        foreach (var quirk in _quirks)
        {
            if (quirk == null) { continue; }
            _runtimes[quirk] = quirk.CreateRuntime(_bb, rng);
        }
        foreach (var quirk in _runtimeQuirks)
        {
            if (!_runtimes.ContainsKey(quirk)) { _runtimes[quirk] = quirk.CreateRuntime(_bb, rng); }
        }

        RebuildActiveQuirks();
    }

    public void RegisterQuirk(MovementQuirk2D quirk)
    {
        if (quirk == null) { return; }

        _refCounts.TryGetValue(quirk, out int count);
        _refCounts[quirk] = count + 1;
        if (count > 0) { return; }

        _runtimeQuirks.Add(quirk);
        // Before Initialize there is no blackboard to seed from, so Initialize builds the runtime.
        if (_movement != null && !_runtimes.ContainsKey(quirk))
        {
            _runtimes[quirk] = quirk.CreateRuntime(_bb, ResolveRng());
        }
        RebuildActiveQuirks();
    }

    /// <summary>
    /// Drops one reference. A quirk with no reference returns silently — a BehaviorTask's Exit()
    /// fires OnExit() even when Enter() bailed on a failed condition without ever registering.
    /// The runtime is deliberately kept: state flapping between two states carrying the same quirk
    /// would otherwise reset its timers before they ever elapse.
    /// </summary>
    public void UnregisterQuirk(MovementQuirk2D quirk)
    {
        if (quirk == null) { return; }
        if (!_refCounts.TryGetValue(quirk, out int count)) { return; }

        if (count > 1)
        {
            _refCounts[quirk] = count - 1;
            return;
        }

        _refCounts.Remove(quirk);
        _runtimeQuirks.Remove(quirk);
        RebuildActiveQuirks();
    }

    public void ProcessQuirks(Vector2 desiredDirection, Vector2 agentVelocity, float delta)
    {
        if (_movement == null) { return; }

        var ctx = new MovementQuirkContext2D(_movement, desiredDirection, agentVelocity);
        // Indexed rather than foreach: ActiveQuirks is typed as the interface, so foreach would box
        // the List enumerator once per agent per physics frame on an otherwise allocation-free path.
        for (int i = 0; i < ActiveQuirks.Count; i++)
        {
            var quirk = ActiveQuirks[i];
            if (quirk == null || !_runtimes.TryGetValue(quirk, out var runtime)) { continue; }
            quirk.Tick(runtime, in ctx, delta);
        }
    }

    private IRng ResolveRng()
        => _rng ??= EntityRngResolver.ResolveEntityScoped(_bb, SeedKinds.MovementQuirk, this, ref _warnedNoSeed);

    /// <summary>
    /// Distinct is load-bearing: one quirk must tick once however many owners hold it. The refcount
    /// enforces that among runtime registrations, but the exported array bypasses it — a quirk that
    /// is both always-on and state-scoped, or listed twice in the array, would otherwise tick twice
    /// per frame against a single shared runtime and silently run at double rate.
    /// </summary>
    private void RebuildActiveQuirks()
    {
        ActiveQuirks = _quirks.Concat(_runtimeQuirks).Distinct().ToList();
    }

    #region Test Helpers
#if TOOLS
    internal void SetQuirks(GColl.Array<MovementQuirk2D> quirks) => _quirks = quirks;
#endif
    #endregion
}
