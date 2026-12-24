using Godot;
using Jmodot.Core.Combat;
using Jmodot.Core.Combat.Status;

namespace Jmodot.Implementation.Combat.Status;

/// <summary>
/// Status runner whose life clock is an integrity pool rather than a timer. The pool is authored
/// directly, drains at <see cref="DecayDps"/> every physics frame, and ends the status when it hits
/// zero. Incoming damage chips that same pool through <see cref="ApplyIntegrityDamage"/>, so "how
/// long does this last" and "how much punishment does it absorb" are one authored quantity instead
/// of two that drift apart.
///
/// Duration is derived and stored nowhere: <c>integrity / DecayDps</c>. Authoring the pool rather
/// than the duration is what keeps the two independent — with duration authored, any factor that
/// scales the decay rate also scales the pool, so making something decay faster would also make it
/// tougher to break.
/// </summary>
public abstract partial class IntegrityStatusRunner : StatusRunner, IDurationRefreshable
{
    /// <summary>
    /// Integrity lost per second under nominal conditions, before any multiplier the subclass
    /// resolves. The only rate on this type — everything else is a pool size.
    /// </summary>
    [Export] private float _baseDecayDps = 20f;

    public float MaxIntegrity { get; private set; }
    public float CurrentIntegrity { get; private set; }
    public float DecayDps { get; private set; }

    // Decay and chips are told apart so a renewal can hand back the first and never the second.
    private float _melted;
    // A status hands back at most one pool over its life, so doses that never stop cannot hold it forever.
    private float _renewable;

    /// <summary>Sets the pool. The authored value IS the integrity — nothing derives it.</summary>
    protected void SetupIntegrity(float integrity)
    {
        MaxIntegrity = integrity;
        CurrentIntegrity = integrity;
        _melted = 0f;
        _renewable = integrity;
    }

    /// <summary>
    /// Gives back what decay took, never what chips took: at most the incoming pool per call, and one pool
    /// over the status's life. A stronger incoming pool also raises this one by the difference.
    /// </summary>
    public bool RefreshDuration(StatusRunner source)
    {
        if (source is not IntegrityStatusRunner { MaxIntegrity: > 0f } incoming) { return false; }

        var stronger = Mathf.Max(0f, incoming.MaxIntegrity - MaxIntegrity);
        MaxIntegrity += stronger;
        CurrentIntegrity += stronger;
        _renewable += stronger;

        // A weak dose must not renew a strong status in full.
        var restored = Mathf.Min(Mathf.Min(_melted, _renewable), incoming.MaxIntegrity);
        CurrentIntegrity += restored;
        _melted -= restored;
        _renewable -= restored;
        return true;
    }

    public override void Start(ICombatant target, HitContext context)
    {
        base.Start(target, context);
        RecomputeDecayDps();
    }

    /// <summary>
    /// Re-resolves <see cref="DecayDps"/> from the base rate and the current multiplier.
    /// Deliberately not public: a public recompute is precisely the affordance that would let an
    /// ambient system reach into the runner and invert the dependency. A subclass that reacts to an
    /// ambient change calls this from its own handler, so the runner still pulls.
    /// </summary>
    protected void RecomputeDecayDps() => DecayDps = _baseDecayDps * ResolveDecayMultiplier(Target);

    /// <summary>
    /// Multiplier applied to the base decay rate; the base contributes nothing (1). This is the
    /// single composition point for everything that modulates decay — target resistance, ambient
    /// conditions — so none of those needs to add public surface to this type.
    /// </summary>
    protected virtual float ResolveDecayMultiplier(ICombatant target) => 1f;

    /// <summary>
    /// Chips integrity and reports whether the pool depleted. Does NOT end the status: what a
    /// depletion costs the target is the caller's to decide, so the decision is handed back rather
    /// than ending here and leaving the caller's consequences unapplied.
    /// </summary>
    public IntegrityDamageResult ApplyIntegrityDamage(float amount, IntegrityDamageSource source)
    {
        CurrentIntegrity -= amount;
        return new IntegrityDamageResult(CurrentIntegrity <= 0f, CurrentIntegrity);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsStopped) { return; }

        var decay = DecayDps * (float)delta;
        CurrentIntegrity -= decay;
        _melted += decay;
        if (CurrentIntegrity <= 0f)
        {
            OnIntegrityDepleted();
        }
    }

    /// <summary>
    /// Decay drained the pool. Implementors end the status with whatever reason fits their domain.
    /// </summary>
    protected abstract void OnIntegrityDepleted();

    #region Test Helpers
#if TOOLS
    internal void _TestSetDecayDps(float v) => DecayDps = v;

    internal float _TestResolveDecayMultiplier(ICombatant target) => ResolveDecayMultiplier(target);
#endif
    #endregion
}
