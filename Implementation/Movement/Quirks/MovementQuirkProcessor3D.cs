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
/// Per-entity host for <see cref="MovementQuirk3D" /> Resources and the per-agent runtime state
/// they cannot hold themselves. Mirrors the steering processor's registry shape: an exported
/// always-on array plus refcounted runtime registration from States and BehaviorActions.
/// </summary>
[GlobalClass]
public partial class MovementQuirkProcessor3D : Node
{
    /// <summary>Always-on quirks for this entity, active for its whole life.</summary>
    [Export] private GColl.Array<MovementQuirk3D> _quirks = new();

    private readonly List<MovementQuirk3D> _runtimeQuirks = new();
    private readonly Dictionary<MovementQuirk3D, int> _refCounts = new();
    private readonly Dictionary<MovementQuirk3D, MovementQuirkRuntime> _runtimes = new();

    private IBlackboard? _bb;
    private IMovementProcessor3D _movement = null!;
    private IRng? _rng;
    private bool _warnedNoSeed;
    private int _driveSuspensions;

    /// <summary>
    /// Exported quirks followed by runtime-registered ones, in insertion order. Impulses sum, so
    /// order does not change the outcome.
    /// </summary>
    public IReadOnlyList<MovementQuirk3D> ActiveQuirks { get; private set; } = new List<MovementQuirk3D>();

    /// <summary>
    /// Wires the processor. Registrations and drive holds made before the first call are kept; calling it
    /// again starts a new life and drops them.
    /// </summary>
    public void Initialize(IBlackboard? bb, IMovementProcessor3D movement, IRng? rngOverride = null)
    {
        bool rewiring = _movement != null;
        _bb = bb;
        _movement = movement;
        _rng = rngOverride;

        if (rewiring)
        {
            _runtimeQuirks.Clear();
            _refCounts.Clear();
            _driveSuspensions = 0;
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

    public void RegisterQuirk(MovementQuirk3D quirk)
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
        JmoLogger.Debug(this, $"[Quirk] Activated '{QuirkLabel(quirk)}' (active={ActiveQuirks.Count})");
    }

    /// <summary>
    /// Drops one reference. A quirk with no reference returns silently — a BehaviorTask's Exit()
    /// fires OnExit() even when Enter() bailed on a failed condition without ever registering.
    /// The runtime is deliberately kept: state flapping between two states carrying the same quirk
    /// would otherwise reset its timers before they ever elapse.
    /// </summary>
    public void UnregisterQuirk(MovementQuirk3D quirk)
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
        JmoLogger.Debug(this, $"[Quirk] Deactivated '{QuirkLabel(quirk)}' (active={ActiveQuirks.Count})");
    }

    private static string QuirkLabel(MovementQuirk3D quirk)
        => string.IsNullOrEmpty(quirk.ResourceName) ? quirk.GetType().Name : quirk.ResourceName;

    /// <summary>
    /// Runs this tick's quirks and returns the direction the movement strategy should consume.
    /// Returns <paramref name="desiredDirection" /> unchanged when no processor is wired, while
    /// drive is suspended, and when every drive gate permits; returns <see cref="Vector3.Zero" />
    /// when any gate denies. The supplied direction is never altered — steering output stays
    /// steering output.
    /// <para>
    /// Two indexed passes: every drive gate answers before any impulse tick, and gates are never
    /// short-circuited, so a denying gate cannot stop a later gait's clock from advancing. While
    /// drive is suspended the gate pass is skipped entirely, so every gait's clock holds, but the
    /// impulse pass still runs.
    /// </para>
    /// </summary>
    public Vector3 ProcessQuirks(Vector3 desiredDirection, Vector3 agentVelocity, float delta)
    {
        if (_movement == null) { return desiredDirection; }

        bool permitsDrive = true;
        if (_driveSuspensions == 0)
        {
            // Indexed rather than foreach: ActiveQuirks is typed as the interface, so foreach would
            // box the List enumerator once per agent per physics frame on an allocation-free path.
            for (int i = 0; i < ActiveQuirks.Count; i++)
            {
                var quirk = ActiveQuirks[i];
                if (quirk == null || !_runtimes.TryGetValue(quirk, out var runtime)) { continue; }
                if (!quirk.TickDrive(runtime, delta)) { permitsDrive = false; }
            }
        }

        var gatedDirection = permitsDrive ? desiredDirection : Vector3.Zero;
        var ctx = new MovementQuirkContext3D(_movement, gatedDirection, agentVelocity);
        for (int i = 0; i < ActiveQuirks.Count; i++)
        {
            var quirk = ActiveQuirks[i];
            if (quirk == null || !_runtimes.TryGetValue(quirk, out var runtime)) { continue; }
            quirk.Tick(runtime, in ctx, delta);
        }
        return gatedDirection;
    }

    /// <summary>
    /// Holds every drive gate for a scoped owner. Refcounted: nested or overlapping owners stack,
    /// and drive resumes only after the last hold releases. While held, gait clocks do not advance.
    /// </summary>
    public void SuspendDrive() => _driveSuspensions++;

    /// <summary>
    /// Drops one drive hold. An unmatched call is inert, so a release path that also runs after a
    /// failed acquisition cannot drive the count negative or release another owner's hold.
    /// </summary>
    public void ResumeDrive()
    {
        if (_driveSuspensions > 0) { _driveSuspensions--; }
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
    internal void SetQuirks(GColl.Array<MovementQuirk3D> quirks) => _quirks = quirks;

    /// <summary>The runtime the processor holds for <paramref name="quirk"/>, or null.</summary>
    internal MovementQuirkRuntime? FindRuntime(MovementQuirk3D quirk)
        => _runtimes.TryGetValue(quirk, out var runtime) ? runtime : null;
#endif
    #endregion
}
