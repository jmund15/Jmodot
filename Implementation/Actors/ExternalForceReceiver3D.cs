namespace Jmodot.Implementation.Actors;

using System.Collections.Generic;
using AI.BB;
using Core.Actors;
using Core.AI.BB;
using Core.Environment;
using Core.Pooling;
using Core.Stats;
using Shared;

/// <summary>What the outside world does to a body in one tick, with the body's resistance already taken off.</summary>
/// <param name="Acceleration">Forces, to add to the body's velocity over the tick.</param>
/// <param name="Drift">Offsets nothing holds the body with: wind, belts. Added to this tick's move only.</param>
/// <param name="Carry">The share of a capture source's motion its hold gives the body. Added to this tick's move only.</param>
/// <param name="Toss">
/// The last carry, on the one tick after a carry ends, to add to the body's own velocity: what carried it lets go and it flies on.
/// </param>
public readonly record struct ExternalPush(Vector3 Acceleration, Vector3 Drift, Vector3 Carry, Vector3 Toss);

/// <summary>
///     A component that should be attached to any character or actor that can be affected
///     by external environmental forces and velocity offsets. It uses a Godot Area3D to detect
///     and collect all active providers in its vicinity, aggregating their effects into
///     clean vectors that the MovementProcessor can query.
/// </summary>
[GlobalClass]
public partial class ExternalForceReceiver3D : Area3D, IPoolResetable, IBlackboardProvider, IExternalForceReceiver
{
    /// <summary>
    /// Shares <see cref="BBDataSig.ExternalForceReceiver"/> with the 2D receiver: consumers
    /// address the concept, not the dimension, so a 2D/3D swap stays transparent to them.
    /// </summary>
    public (StringName Key, object Value)? Provision => (BBDataSig.ExternalForceReceiver, this);

    /// <summary>How long a carry that ended still counts as the reason a body moves: for its toss, and for a wall it hits.</summary>
    private const float CarryMemorySeconds = 0.1f;

    /// <summary>
    /// What a pull, a drag or a wave can do to this body. Empty: the body takes every push in full, is never
    /// overpowered and is never tossed, as loose things are.
    /// </summary>
    [Export] public ForceControlPolicy? ControlPolicy { get; set; }

    #region IExternalForceReceiver

    /// <inheritdoc/>
    public float GetCaptureForceMagnitude(Node target)
        => target is Node3D t ? GetCaptureForce(t).Length() : 0f;

    /// <inheritdoc/>
    public float GetTotalForceMagnitude(Node target)
        => target is Node3D t ? GetTotalForce(t).Length() : 0f;

    /// <inheritdoc/>
    public Node? GetDominantForceSourceNode(Node target)
        => target is Node3D t ? GetDominantForceSource(t).source : null;

    ForceControlPolicy IExternalForceReceiver.ControlPolicy => this.ControlPolicy ?? ForceControlPolicy.Default;

    /// <inheritdoc/>
    public float GetHold(Node target, IStatProvider? stats)
    {
        if (target is not Node3D body) { return 0f; }
        float pull = 0f;
        foreach (var provider in this.EnumerateActiveCaptureForceProviders()) { pull += provider.GetHoldFor(body); }
        return pull > 0f ? pull / (this.ControlPolicy?.Resistance(stats) ?? 1f) : 0f;
    }

    /// <inheritdoc/>
    public bool IsCarried => this.RecentCarry != Vector3.Zero;

    #endregion

    // Using HashSets provides efficient add/remove operations and prevents duplicates.
    private readonly HashSet<IForceProvider3D> _activeAreaProviders = new();
    private readonly HashSet<IForceProvider3D> _internalProviders = new();
    private readonly HashSet<IVelocityOffsetProvider3D> _activeOffsetProviders = new();

    // Track signal connection state - Godot signals throw errors when disconnecting nonexistent handlers
    private bool _signalsConnected;

    private Vector3 _borne;
    private ulong _borneTick;
    private Vector3 _owedToss;
    private bool _overpowered;

    public override void _Ready()
    {
        if (this.ControlPolicy is { } policy && !(policy.RegainThreshold < policy.LossThreshold))
        {
            JmoLogger.Error(this, $"[Force] ControlPolicy frees a body at a hold of {policy.RegainThreshold}, which is not below the "
                + $"{policy.LossThreshold} that overpowers it: a body on the edge would flicker between the two.");
        }

        // Connect signals only if not already connected (prevents duplicates on pool reuse)
        if (!_signalsConnected)
        {
            this.AreaEntered += OnProviderEntered;
            this.AreaExited += OnProviderExited;
            _signalsConnected = true;
        }
    }

    /// <summary>
    /// Resets state for object pooling. Called automatically via IPoolResetable when parent returns to pool.
    /// CRITICAL: Prevents stale external references after multiple pool cycles.
    /// </summary>
    public void OnPoolReset()
    {
        // 1. Clear EXTERNAL provider sets only - prevents stale references to areas the spell was in
        // NOTE: DO NOT clear _internalProviders! These are child nodes (e.g., GravityProviderCapability)
        // that persist across pool cycles and register themselves once in _Ready().
        // Clearing them would break gravity since _Ready() doesn't re-run on pool activation.
        _activeAreaProviders.Clear();
        _activeOffsetProviders.Clear();
        _borne = Vector3.Zero;
        _overpowered = false;
        _owedToss = Vector3.Zero;

        // 2. Disconnect signals to prevent duplication on next activation
        // NOTE: Signals stay connected across pool cycles since _signalsConnected persists.
        // This is intentional - the handlers are still valid and we just clear the provider sets.
    }

    public void RegisterInternalProvider(IForceProvider3D provider)
    {
        _internalProviders.Add(provider);
    }

    public void UnregisterInternalProvider(IForceProvider3D provider)
    {
        _internalProviders.Remove(provider);
    }

    private void OnProviderEntered(Area3D area)
    {
        if (area is IForceProvider3D forceProvider)
        {
            _activeAreaProviders.Add(forceProvider);
        }

        if (area is IVelocityOffsetProvider3D offsetProvider)
        {
            _activeOffsetProviders.Add(offsetProvider);
        }
    }

    private void OnProviderExited(Area3D area)
    {
        if (area is IForceProvider3D forceProvider)
        {
            _activeAreaProviders.Remove(forceProvider);
        }

        if (area is IVelocityOffsetProvider3D offsetProvider)
        {
            _activeOffsetProviders.Remove(offsetProvider);
        }
    }

    /// <summary>
    /// How fast and which way the body is being borne along: its carry and, once it is overpowered, its own speed that
    /// way, which its carrier's pull has given it. Before that it moves by itself, and its own speed is no carry. Zero once
    /// a tenth of a second has passed without a carry.
    /// </summary>
    public Vector3 RecentCarry
        => Engine.GetPhysicsFrames() - this._borneTick <= CarryMemorySeconds * Engine.PhysicsTicksPerSecond ? this._borne : Vector3.Zero;

    /// <summary>
    /// Everything outside <paramref name="target"/> that moves it this tick. Call it once per movement tick: it is what
    /// remembers a carry and pays the toss. Without a <see cref="ControlPolicy"/> the body takes every push in full and
    /// <paramref name="stats"/> is never read.
    /// </summary>
    public ExternalPush Resolve(Node3D target, IStatProvider? stats)
    {
        if (this.ControlPolicy is not { } policy)
        {
            return new ExternalPush(this.GetTotalForce(target), this.GetTotalVelocityOffset(target), Vector3.Zero, Vector3.Zero);
        }

        float? known = null;
        float Resistance() => known ??= policy.Resistance(stats);
        Vector3 Resisted(Vector3 push) => push == Vector3.Zero ? push : push / Resistance();

        Vector3 free = Vector3.Zero, resisted = Vector3.Zero;
        float? pull = null;
        AddForces(this._activeAreaProviders, target, ref free, ref resisted, ref pull);
        AddForces(this._internalProviders, target, ref free, ref resisted, ref pull);

        float hold = pull > 0f ? pull.Value / Resistance() : 0f;
        this._overpowered = hold >= policy.LossThreshold || (this._overpowered && hold >= policy.RegainThreshold);
        float share = policy.CarryShare(hold, this._overpowered);
        Vector3 drift = Vector3.Zero, carry = Vector3.Zero;
        float fastest = 0f;
        bool carried = false;
        foreach (var provider in this._activeOffsetProviders)
        {
            if (!GodotObject.IsInstanceValid((GodotObject)provider)) { continue; }
            var offset = provider.GetVelocityOffsetFor(target);
            // Where nothing here pulls at all, a capture source still moves things, as an ordinary current does.
            if (!provider.IsCaptureOffset || pull == null)
            {
                drift += offset;
                continue;
            }
            carry += offset;
            fastest = Mathf.Max(fastest, offset.Length());
            carried |= share > 0f;
        }
        carry = carry.LimitLength(fastest) * share;

        if (carried) { this.RememberCarry(target, carry, share); }
        return new ExternalPush(free + Resisted(resisted), Resisted(drift), carry, carried ? Vector3.Zero : this.TakeToss());
    }

    private static void AddForces(HashSet<IForceProvider3D> providers, Node3D target, ref Vector3 free, ref Vector3 resisted, ref float? pull)
    {
        foreach (var provider in providers)
        {
            if (!GodotObject.IsInstanceValid((GodotObject)provider)) { continue; }
            if (provider.IgnoresResistance) { free += provider.GetForceFor(target); }
            else { resisted += provider.GetForceFor(target); }
            if (!provider.IsCaptureForce) { continue; }
            float hold = provider.GetHoldFor(target);
            // One field can offer itself as a force and as an offset and give only the offset. Then it does not pull.
            if (hold > 0f || provider is not IVelocityOffsetProvider3D) { pull = (pull ?? 0f) + hold; }
        }
    }

    // A carry of zero is remembered too: the body already goes as fast as its carrier, and letting go adds nothing.
    private void RememberCarry(Node3D target, Vector3 carry, float share)
    {
        var way = (carry != Vector3.Zero ? carry : this._borne).Normalized();
        float own = this._overpowered ? Mathf.Max(0f, target.ResolveLinearVelocity().Dot(way)) : 0f;
        this._borne = carry + (way * own * share);
        this._borneTick = Engine.GetPhysicsFrames();
        this._owedToss = carry;
    }

    private Vector3 TakeToss()
    {
        var toss = this.IsCarried ? this._owedToss : Vector3.Zero;
        this._owedToss = Vector3.Zero;
        return toss;
    }

    /// <summary>
    /// Finds the force provider contributing the strongest force to the target.
    /// Returns the provider as a Node3D for BB storage, or null if no providers are active.
    /// </summary>
    public (Node3D? source, Vector3 force) GetDominantForceSource(Node3D target)
    {
        Node3D? dominantSource = null;
        var dominantForce = Vector3.Zero;
        var maxMagnitudeSq = 0f;

        foreach (var provider in _activeAreaProviders)
        {
            if (!GodotObject.IsInstanceValid((GodotObject)provider))
            {
                continue;
            }

            var force = provider.GetForceFor(target);
            var magSq = force.LengthSquared();
            if (magSq > maxMagnitudeSq)
            {
                maxMagnitudeSq = magSq;
                dominantForce = force;
                dominantSource = provider as Node3D;
            }
        }

        foreach (var provider in _internalProviders)
        {
            if (!GodotObject.IsInstanceValid((GodotObject)provider))
            {
                continue;
            }

            var force = provider.GetForceFor(target);
            var magSq = force.LengthSquared();
            if (magSq > maxMagnitudeSq)
            {
                maxMagnitudeSq = magSq;
                dominantForce = force;
                dominantSource = provider as Node3D;
            }
        }

        // Also check velocity offset providers (wave drag is offset-based)
        foreach (var provider in _activeOffsetProviders)
        {
            if (!GodotObject.IsInstanceValid((GodotObject)provider))
            {
                continue;
            }

            var offset = provider.GetVelocityOffsetFor(target);
            var magSq = offset.LengthSquared();
            if (magSq > maxMagnitudeSq)
            {
                maxMagnitudeSq = magSq;
                dominantForce = offset;
                dominantSource = provider as Node3D;
            }
        }

        return (dominantSource, dominantForce);
    }

    /// <summary>
    /// Yields the union of area + internal force providers that opt-in to capture
    /// detection via <see cref="IForceProvider3D.IsCaptureForce"/>. Single source of
    /// truth for the capture-vs-ambient filter; consumed by GetCaptureForce and
    /// DescribeActiveCaptureProviders so the predicate cannot drift between sites.
    /// </summary>
    private IEnumerable<IForceProvider3D> EnumerateActiveCaptureForceProviders()
    {
        foreach (var p in _activeAreaProviders)
        {
            if (p.IsCaptureForce && GodotObject.IsInstanceValid((GodotObject)p))
            {
                yield return p;
            }
        }

        foreach (var p in _internalProviders)
        {
            if (p.IsCaptureForce && GodotObject.IsInstanceValid((GodotObject)p))
            {
                yield return p;
            }
        }
    }

    /// <summary>
    /// Yields offset providers that opt-in to capture detection via
    /// <see cref="IVelocityOffsetProvider3D.IsCaptureOffset"/>.
    /// </summary>
    private IEnumerable<IVelocityOffsetProvider3D> EnumerateActiveCaptureOffsetProviders()
    {
        foreach (var p in _activeOffsetProviders)
        {
            if (p.IsCaptureOffset && GodotObject.IsInstanceValid((GodotObject)p))
            {
                yield return p;
            }
        }
    }

    /// <summary>
    /// Builds a one-line summary of currently-active capture providers and their
    /// per-provider force/offset magnitudes for diagnostic logging. Empty string when
    /// no capture providers are active. Cheap enough for log-on-transition use; do
    /// not call every physics tick.
    /// </summary>
    public string DescribeActiveCaptureProviders(Node3D target)
    {
        var sb = new System.Text.StringBuilder();
        var first = true;

        foreach (var provider in EnumerateActiveCaptureForceProviders())
        {
            if (!first) { sb.Append(", "); }
            first = false;
            var node = provider as Node3D;
            sb.Append($"{node?.Name ?? "?"}=force:{provider.GetForceFor(target).Length():F2}");
        }

        foreach (var provider in EnumerateActiveCaptureOffsetProviders())
        {
            if (!first) { sb.Append(", "); }
            first = false;
            var node = provider as Node3D;
            sb.Append($"{node?.Name ?? "?"}=offset:{provider.GetVelocityOffsetFor(target).Length():F2}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Aggregates only forces from providers that opt-in via
    /// <see cref="IForceProvider3D.IsCaptureForce"/> — the subset of forces that should
    /// count toward control-loss detection. Excludes baseline forces (gravity) so the
    /// actor can still be subject to gravity without being classified as "captured."
    /// </summary>
    public Vector3 GetCaptureForce(Node3D target)
    {
        var totalForce = Vector3.Zero;
        foreach (var provider in EnumerateActiveCaptureForceProviders())
        {
            totalForce += provider.GetForceFor(target);
        }
        return totalForce;
    }

    /// <summary>
    /// Aggregates only velocity offsets from providers that opt-in via
    /// <see cref="IVelocityOffsetProvider3D.IsCaptureOffset"/> — the subset of offsets
    /// that should count toward control-loss detection.
    /// </summary>
    public Vector3 GetCaptureVelocityOffset(Node3D target)
    {
        var totalOffset = Vector3.Zero;
        foreach (var provider in EnumerateActiveCaptureOffsetProviders())
        {
            totalOffset += provider.GetVelocityOffsetFor(target);
        }
        return totalOffset;
    }

    /// <summary>
    ///     Calculates the total aggregated force from all currently active environmental zones.
    ///     Forces are stored in velocity and affected by friction next frame.
    /// </summary>
    /// <param name="target">The actor being affected, passed to the force provider for context.</param>
    /// <returns>A single Vector3 representing the sum of all external forces for this frame.</returns>
    public Vector3 GetTotalForce(Node3D target)
    {
        var totalForce = Vector3.Zero;

        foreach (var provider in _activeAreaProviders)
        {
            if (GodotObject.IsInstanceValid((GodotObject)provider))
            {
                totalForce += provider.GetForceFor(target);
            }
        }

        foreach (var provider in _internalProviders)
        {
            if (GodotObject.IsInstanceValid((GodotObject)provider))
            {
                totalForce += provider.GetForceFor(target);
            }
        }

        return totalForce;
    }

    /// <summary>
    ///     Gets total velocity offset from all active offset providers.
    ///     Offsets are NOT stored - calculated fresh each frame for friction-independent effects.
    /// </summary>
    /// <param name="target">The actor being affected.</param>
    /// <returns>A single Vector3 representing the sum of all velocity offsets for this frame.</returns>
    public Vector3 GetTotalVelocityOffset(Node3D target)
    {
        var totalOffset = Vector3.Zero;

        foreach (var provider in _activeOffsetProviders)
        {
            if (GodotObject.IsInstanceValid((GodotObject)provider))
            {
                totalOffset += provider.GetVelocityOffsetFor(target);
            }
        }

        return totalOffset;
    }
}
