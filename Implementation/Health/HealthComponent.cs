namespace Jmodot.Implementation.Health;

// HealthComponent.cs
using Godot;
using System;
using Jmodot.Implementation.Shared;
using AI.BB;
using Jmodot.Core.Combat.EffectDefinitions;
using Jmodot.Core.Components;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Stats;
using Jmodot.Core.Health;
using Jmodot.Core.Pooling;
using Jmodot.Core.Shared.Attributes;
using Attribute = Core.Stats.Attribute;

/// <summary>
/// Manages the health state of an entity, acting as a bridge between the IStatProvider
/// and health-related game logic. It functions as a robust state machine for an entity's
/// life cycle, orchestrating damage, healing, death, and resurrection.
///
/// This component does not own the MaxHealth stat; it reads it from the StatController,
/// treating it as the single source of truth for the entity's health potential. It enforces
/// strict rules for state transitions, such as preventing healing while dead and requiring
/// an explicit call to Resurrect() for revival.
///
/// Required BBDataSig Keys:
/// - "IStatProvider": An instance of a class implementing IStatProvider.
/// </summary>
[GlobalClass]
public partial class HealthComponent : Node, IComponent, IHealth, IDamageable, IHealable, IBlackboardProvider, IPoolResetable
{
    #region IBlackboardProvider Implementation
    /// <summary>
    /// Auto-registers this component with the blackboard during EntityNodeComponentsInitializer.
    /// </summary>
    public (StringName Key, object Value)? Provision => (BBDataSig.HealthComponent, this);
    #endregion

    #region Dependencies & Configuration

    /// <summary>Maximum health: a fixed number or one worked out from stats.</summary>
    [ExportGroup("Stat System Integration")]
    [Export, RequiredExport]
    private BaseFloatValueDefinition _maxHealthDefinition = null!;

    /// <summary>
    /// If true, current health will scale proportionally when max health changes.
    /// If false, it will remain the same unless it exceeds the new max.
    /// </summary>
    [ExportGroup("Configuration")]
    [Export]
    public bool ChangeHealthOnMaxChange { get; private set; } = true;

    /// <summary>
    /// If true, TakeDamage deals no damage and raises OnHitSuppressed instead, while other combat
    /// effects (knockback) still apply. Use this for "no damage but still physical" states like
    /// Collection phase.
    /// </summary>
    /// <remarks>
    /// Unlike HurtboxComponent3D.IsInvulnerable which blocks ALL hit processing,
    /// IsDamageImmune only blocks damage while allowing the combat effect flow to
    /// continue - meaning knockback and other effects still work normally.
    /// </remarks>
    [Export]
    public bool IsDamageImmune { get; set; } = false;

    /// <summary>
    /// If true, the entity can take damage but never dies (health caps at 1HP).
    /// OnDamaged still fires for visual feedback; OnDied never fires.
    /// </summary>
    [Export]
    public bool IsIndestructible { get; set; } = false;

    #endregion

    #region Events (IHealth, IDamageable, IHealable)

    /// <summary>
    /// Fired whenever CurrentHealth changes for any reason.
    /// </summary>
    public event Action<HealthChangeEventArgs> OnHealthChanged = delegate { };

    /// <summary>
    /// Fired when the final calculated value of the MaxHealth stat changes.
    /// </summary>
    public event Action<float> OnMaxHealthChanged = delegate { };

    /// <summary>
    /// Fired only when the entity transitions from an alive state to a dead state.
    /// </summary>
    public event Action<HealthChangeEventArgs> OnDied = delegate { };

    /// <summary>
    /// Fired only when the entity is explicitly resurrected from a dead state.
    /// </summary>
    public event Action<HealthChangeEventArgs> OnResurrected = delegate { };

    /// <summary>
    /// Fired whenever the entity's health decreases due to damage.
    /// </summary>
    public event Action<HealthChangeEventArgs> OnDamaged = delegate { };

    /// <summary>
    /// Fired whenever the entity's health increases due to healing.
    /// </summary>
    public event Action<HealthChangeEventArgs> OnHealed = delegate { };

    /// <summary>
    /// Fired when a hit's damage was fully suppressed: by an absolute-immunity operand, or by
    /// <see cref="IsDamageImmune"/> — see <see cref="IHealth.OnHitSuppressed"/>.
    /// </summary>
    public event Action<HealthChangeEventArgs> OnHitSuppressed = delegate { };

    #endregion

    #region Public Properties

    /// <summary>
    /// The current health of the entity. Read-only from the outside.
    /// </summary>
    public float CurrentHealth => _currentHealth;

    /// <summary>
    /// The maximum health of the entity. This is a computed property that fetches
    /// the value directly from the IStatProvider, ensuring it's always up-to-date.
    /// </summary>
    public float MaxHealth => _maxHealthDefinition?.ResolveFloatValue(_statProvider) ?? 0f;

    /// <summary>
    /// The definitive life/death state of the entity.
    /// </summary>
    public bool IsDead { get; private set; }

    #endregion

    #region Private State

    private IStatProvider? _statProvider;
    private float _currentHealth;
    private float _lastResolvedMaxHealth;
    private (bool DamageImmune, bool Indestructible)? _authoredGates;

    #endregion

    /// <summary>
    /// Replaces the maximum health the Inspector gave this, for a thing whose health is only known in play. Set before
    /// the component starts, it is the health it starts with. Set later, it acts as any change of the maximum does.
    /// </summary>
    public void SetMaxHealth(BaseFloatValueDefinition definition)
    {
        _maxHealthDefinition = definition;
        OnMaxHealthMayHaveChanged();
    }

    #region IComponent Implementation

    public bool IsInitialized { get; private set; }

    public bool Initialize(IBlackboard bb)
    {
        if (_maxHealthDefinition == null)
        {
            JmoLogger.Error(this, $"{nameof(_maxHealthDefinition)} must be assigned in the inspector for {nameof(HealthComponent)}.");
            return false;
        }

        // Stats are optional — ConstantFloatDefinition doesn't need them
        bb.TryGet(BBDataSig.Stats, out _statProvider);

        // Initialize health to its starting maximum value from the definition.
        float startingHealth = MaxHealth;
        if (!(startingHealth > 0f))
        {
            JmoLogger.Error(this, $"{nameof(HealthComponent)} needs a maximum health above 0; it resolved to {startingHealth}.");
            return false;
        }
        _currentHealth = startingHealth;
        _lastResolvedMaxHealth = _currentHealth;
        _authoredGates ??= (IsDamageImmune, IsIndestructible);
        IsInitialized = true;
        Initialized();
        return true;
    }

    public void OnPostInitialize()
    {
        // Subscribe to changes in the MaxHealth stat after all components are initialized.
        // Only subscribe if stats are available (ConstantFloatDefinition doesn't use stats).
        if (_statProvider != null)
        {
            this.BindWhileInTree<IStatProvider, Action<Attribute, Variant>>(_statProvider, OnStatProviderStatChanged,
                static (stats, handler) => stats.OnStatChanged += handler,
                static (stats, handler) => stats.OnStatChanged -= handler);
        }

        // Emit initial values for any listeners that are set up during their own Initialize phase.
        OnMaxHealthChanged.Invoke(MaxHealth);
    }

    public event Action Initialized = delegate { };

    #endregion

    #region IPoolResetable Implementation

    /// <summary>
    /// Resets health state for pool reuse. Clears all event subscribers to prevent
    /// handler accumulation across pool cycles. Two load-bearing reasons:
    /// (1) SpellBehavior.Initialize subscribes OnDied += _ => Destroy(...) every cycle —
    /// without clearing, the Nth reuse fires N death handlers, cascading Destroy calls.
    /// (2) SpellBehavior.WireHealthToSize subscribes anonymous lambdas to OnHealthChanged
    /// with NO matching `-=` path; the wide wipe is their only cleanup. Narrowing the wipe
    /// causes scale-state divergence (PooledSpell_ScaleConsistent_Across10Cycles fails).
    ///
    /// This component is invoked by SpellResetHelper only for SPELLS in the pool; NPCs do
    /// not pool, so sibling subscribers like HitFlashComponent on NPCs are NOT affected
    /// by this wipe (their subscription persists for the node's full lifetime). If a future
    /// pooled-NPC scenario emerges, the right shape is for the sibling to implement
    /// IPoolResetable and re-subscribe in its own OnPoolReset.
    /// </summary>
    public void OnPoolReset()
    {
        // Clear all event subscribers to prevent accumulation
        OnHealthChanged = delegate { };
        OnMaxHealthChanged = delegate { };
        OnDied = delegate { };
        OnResurrected = delegate { };
        OnDamaged = delegate { };
        OnHealed = delegate { };
        OnHitSuppressed = delegate { };

        // Reset state
        _currentHealth = 0;
        _lastResolvedMaxHealth = 0;
        IsDead = false;
        if (_authoredGates is { } gates)
        {
            IsDamageImmune = gates.DamageImmune;
            IsIndestructible = gates.Indestructible;
        }
        IsInitialized = false;
    }

    #endregion

    #region Public API (IDamageable & IHealable)

    /// <summary>
    /// Inflicts damage upon the component. Damage is ignored if the entity is already dead.
    /// </summary>
    /// <param name="amount">The positive, finite amount of health to remove. A non-finite amount is ignored with a warning.</param>
    /// <param name="source">The object responsible for the damage (e.g., a projectile, player, or status effect).</param>
    /// <param name="kind">Categorizes the damage cause; carried into HealthChangeEventArgs so feedback subscribers can filter (e.g., HitFlash skips Tick).</param>
    /// <param name="impactDirection">The direction the blow travelled, when the caller knows it; carried into HealthChangeEventArgs for impact-aimed feedback such as fragment spray.</param>
    /// <param name="incomingMagnitudeScale">The per-application incoming-magnitude operand that scaled this hit's damage; carried into HealthChangeEventArgs so feedback can label the hit's effectiveness. Defaults to <c>1.0</c> (unscaled) for callers with no operand.</param>
    /// <remarks>
    /// The direction rides on this type rather than on <see cref="IDamageable"/> on purpose — see the
    /// remark on <see cref="IDamageable.TakeDamage"/>. The interface's own narrower entry point is
    /// implemented explicitly below and forwards here, so there is still ONE body.
    /// </remarks>
    public virtual void TakeDamage(float amount, object? source, DamageKind kind = DamageKind.Direct,
        Vector3? impactDirection = null, float incomingMagnitudeScale = 1.0f)
    {
        if (!float.IsFinite(amount))
        {
            JmoLogger.Warning(this, $"TakeDamage ignored a non-finite amount ({amount}) from '{DescribeSource(source)}'.");
            return;
        }

        if (!(amount > 0f) || IsDead || !IsInitialized)
        {
            return;
        }

        if (IsDamageImmune)
        {
            NotifyHitSuppressed(source, kind);
            return;
        }

        float newHealth = _currentHealth - amount;

        // Indestructible: cap at 1HP minimum — takes damage but never dies
        if (IsIndestructible && newHealth <= 0)
        {
            newHealth = Mathf.Min(1f, _currentHealth);
        }

        // Indestructible floor-cap: health unchanged but damage was dealt.
        // Fire events manually so visual feedback (flash, fragments) still triggers.
        if (IsIndestructible && Mathf.IsEqualApprox(newHealth, _currentHealth))
        {
            var args = new HealthChangeEventArgs(_currentHealth, _currentHealth, MaxHealth, source, kind, impactDirection, incomingMagnitudeScale);
            OnHealthChanged.Invoke(args);
            OnDamaged.Invoke(args);
            return;
        }

        SetHealth(newHealth, source, kind, impactDirection, incomingMagnitudeScale);
    }

    void IDamageable.TakeDamage(float amount, object? source, DamageKind kind)
        => TakeDamage(amount, source, kind, null);

    /// <summary>
    /// Raises <see cref="OnHitSuppressed"/> for a hit whose damage was fully suppressed. Obligation:
    /// call ONLY when the hit's damage is fully suppressed — a false immune on a merely-resisted hit
    /// must not be expressible. Does nothing while dead or uninitialized, matching
    /// <see cref="TakeDamage(float, object, DamageKind, Vector3?, float)"/>. Subscribers may rely on
    /// the args carrying <c>IncomingMagnitudeScale = 0</c>.
    /// </summary>
    public void NotifyHitSuppressed(object? source, DamageKind kind)
    {
        if (IsDead || !IsInitialized)
        {
            return;
        }

        var args = new HealthChangeEventArgs(_currentHealth, _currentHealth, MaxHealth, source, kind, null, 0f);
        OnHitSuppressed.Invoke(args);
    }

    /// <summary>
    /// Restores health to the component. Healing is ignored if the entity is dead.
    /// </summary>
    /// <param name="amount">The positive amount of health to restore.</param>
    /// <param name="source">The object responsible for the healing (e.g., a potion, spell, or healing zone).</param>
    public void Heal(float amount, object? source)
    {
        // SAFEGUARD: Standard healing is ignored if the entity is dead.
        // This prevents accidental resurrection from area-of-effect heals.
        if (!float.IsFinite(amount))
        {
            JmoLogger.Warning(this, $"Heal ignored a non-finite amount ({amount}) from '{DescribeSource(source)}'.");
            return;
        }

        if (amount <= 0 || IsDead || !IsInitialized)
        {
            return;
        }

        SetHealth(_currentHealth + amount, source, DamageKind.Heal);
    }

    /// <summary>
    /// Explicitly resurrects the entity, setting its health to a specified value.
    /// This is the ONLY way to bring an entity back from the dead.
    /// </summary>
    /// <param name="healthOnRevive">The amount of health the entity will have after resurrection. Clamped between 1 and MaxHealth.</param>
    /// <param name="source">The object responsible for the resurrection (e.g., a resurrection spell or player ability).</param>
    public void Resurrect(float healthOnRevive, object source)
    {
        // Can only resurrect if currently dead.
        if (!IsDead || !IsInitialized)
        {
            JmoLogger.Warning(this, $"Can't resurrect an entity that isn't dead!");
            return;
        }
        if (float.IsNaN(healthOnRevive))
        {
            JmoLogger.Warning(this, $"Resurrect ignored a NaN health from '{DescribeSource(source)}'.");
            return;
        }

        float previousHealth = 0;
        IsDead = false; // Transition state before invoking events.

        _currentHealth = Mathf.Clamp(healthOnRevive, 1, MaxHealth);

        var eventArgs = new HealthChangeEventArgs(_currentHealth, previousHealth, MaxHealth, source, DamageKind.Heal);

        // Invoke the specific resurrection event first for systems that only care about this transition.
        OnResurrected.Invoke(eventArgs);

        // Then invoke the general change/heal events for broader systems like UI.
        OnHealthChanged.Invoke(eventArgs);
        OnHealed.Invoke(eventArgs);
    }

    /// <summary>
    /// Forces the entity to die by setting its health to zero, past the damage gates
    /// (<see cref="IsDamageImmune"/> and <see cref="IsIndestructible"/>). The death carries
    /// <paramref name="kind"/> on its events; a <see cref="DamageKind.Heal"/> kind is refused.
    /// An entity already at zero health and still alive dies without a health change. Killing an entity
    /// that is already dead, or not yet initialized, does nothing and logs nothing, so a rule-kill
    /// needs no <see cref="IsDead"/> check before it.
    /// </summary>
    /// <param name="source">The object responsible for the kill (e.g., a debug command, kill-zone).</param>
    /// <param name="kind">The cause of the death, carried to subscribers so feedback can filter it.</param>
    public void Kill(object source, DamageKind kind = DamageKind.Removal)
    {
        if (kind == DamageKind.Heal)
        {
            JmoLogger.Warning(this, $"Kill ignored a Heal kind from '{DescribeSource(source)}'.");
            return;
        }
        if (IsDead || !IsInitialized)
        {
            return;
        }
        SetHealth(0, source, kind);
    }

    /// <summary>
    /// Seeds current health outright — for a body that has just come into existence carrying a
    /// state, not for anything that happened to it. Clamps into [0, MaxHealth] and raises
    /// <see cref="OnHealthChanged"/> and nothing else: no damage or heal feedback fires, so a
    /// freshly spawned entity does not flash or squash on its first frame, and no death transition
    /// is performed.
    /// </summary>
    /// <param name="value">
    /// The health to start from. Pass a value above zero for an entity meant to be alive — a zero
    /// leaves it at zero health and still ALIVE, because this verb deliberately never kills.
    /// </param>
    /// <param name="source">The object responsible for the seeding, carried to subscribers.</param>
    /// <remarks>
    /// Ignored before <see cref="Initialize"/>, like every sibling verb: MaxHealth is unresolved
    /// until then, so a clamp would be against nothing.
    /// </remarks>
    public void SetCurrentHealth(float value, object source)
    {
        if (!IsInitialized)
        {
            return;
        }
        if (float.IsNaN(value))
        {
            JmoLogger.Warning(this, $"SetCurrentHealth ignored a NaN value from '{DescribeSource(source)}'.");
            return;
        }

        float previousHealth = _currentHealth;
        float maxHealth = MaxHealth;
        _currentHealth = Mathf.Clamp(value, 0, maxHealth);

        if (Mathf.IsEqualApprox(_currentHealth, previousHealth))
        {
            return;
        }

        OnHealthChanged.Invoke(new HealthChangeEventArgs(
            _currentHealth, previousHealth, maxHealth, source, DamageKind.Reaction));
    }

    /// <summary>
    /// Resets health to maximum. Works whether alive or dead.
    /// If dead, resurrects with full health. If alive, heals to max.
    /// </summary>
    /// <param name="source">The object responsible for the reset (e.g., game manager, reset system).</param>
    public void ResetToFull(object source)
    {
        if (!IsInitialized)
        {
            return;
        }

        if (IsDead)
        {
            Resurrect(MaxHealth, source);
        }
        else
        {
            float missing = MaxHealth - _currentHealth;
            if (missing > 0)
            {
                Heal(missing, source);
            }
        }
    }

    #endregion

    #region Core Logic & Event Handlers

    /// <summary>
    /// The central method for all health modifications. It calculates changes,
    /// clamps values, invokes all relevant events, and handles the death transition.
    /// </summary>
    private void SetHealth(float newHealth, object? source, DamageKind kind = DamageKind.Direct,
        Vector3? impactDirection = null, float incomingMagnitudeScale = 1.0f)
    {
        float previousHealth = _currentHealth;
        float maxHealth = MaxHealth; // Cache for this scope to avoid repeated lookups.

        // Clamp the new health value within the valid range [0, MaxHealth].
        _currentHealth = Mathf.Clamp(newHealth, 0, maxHealth);

        // Death is owed by the state, not by the size of the change: a residue above zero can clamp to a
        // change too small to report, and a living body can already stand at zero.
        bool deathOwed = _currentHealth <= 0f && !IsDead;
        bool unchanged = Mathf.IsEqualApprox(_currentHealth, previousHealth);
        if (unchanged && !(deathOwed && _currentHealth != previousHealth))
        {
            if (deathOwed)
            {
                EnterDeath(new HealthChangeEventArgs(
                    _currentHealth, previousHealth, maxHealth, source, kind, impactDirection, incomingMagnitudeScale));
            }
            return;
        }

        // --- Event Invocation ---
        var eventArgs = new HealthChangeEventArgs(_currentHealth, previousHealth, maxHealth, source, kind, impactDirection, incomingMagnitudeScale);

        // Every health change funnels through here, so this is the one place a combat readout can be
        // both complete and non-duplicated. Direct only: ticks and reactions fire on their own cadence
        // and would turn the readout into wallpaper — they stay on Debug.
        if (kind == DamageKind.Direct)
        {
            JmoLogger.Info(this,
                $"[Health] {previousHealth:F1}→{_currentHealth:F1} ({eventArgs.HealthDelta:F1}) from '{DescribeSource(source)}'");
        }
        else
        {
            JmoLogger.Debug(this,
                $"[Health] {previousHealth:F1}→{_currentHealth:F1} ({eventArgs.HealthDelta:F1}, {kind}) from '{DescribeSource(source)}'");
        }

        OnHealthChanged.Invoke(eventArgs);

        if (kind != DamageKind.Rescale)
        {
            if (eventArgs.HealthDelta < 0)
            {
                OnDamaged.Invoke(eventArgs);
            }
            else
            {
                OnHealed.Invoke(eventArgs);
            }
        }

        // --- State Transition Logic ---
        // This method only handles the transition to death. Resurrection is handled explicitly.
        if (_currentHealth <= 0 && !IsDead)
        {
            EnterDeath(eventArgs);
        }
    }

    private void EnterDeath(HealthChangeEventArgs args)
    {
        IsDead = true;
        OnDied.InvokeIsolated(args, OnDiedSubscriberFault);
    }

    private void OnDiedSubscriberFault(Delegate sub, Exception ex) =>
        JmoLogger.Error(this, $"OnDied subscriber {sub.Target?.GetType().FullName ?? "<static>"} threw {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");

    /// <summary>Best-effort display name for a damage/heal source: its node name when it is a live
    /// Node, otherwise its type name. Never throws and never returns null.</summary>
    private static string DescribeSource(object? source)
    {
        // Reading Name off a FREED node throws ObjectDisposedException, so validity is part of the
        // "never throws" contract — a source that died between the hit and the health write (an
        // attacker killed mid-flight by its own ricochet) is the ordinary case, not an edge one.
        if (source is Node node && GodotObject.IsInstanceValid(node)) { return node.Name.ToString(); }
        return source?.GetType().Name ?? "unknown";
    }

    /// <summary>
    /// Handles stat changes by re-resolving MaxHealth through the definition.
    /// Works with any BaseFloatValueDefinition subclass — the definition decides
    /// whether the changed attribute is relevant.
    /// </summary>
    private void OnStatProviderStatChanged(Attribute attribute, Variant newValue) => OnMaxHealthMayHaveChanged();

    private void OnMaxHealthMayHaveChanged()
    {
        // Defends against late stat broadcasts arriving during the pool-reset → re-Initialize
        // window (subscribers that broadcast in their own _ExitTree can fire here after our
        // OnPoolReset has cleared state but before Initialize runs).
        if (!IsInitialized) { return; }

        float newMaxHealth = MaxHealth;
        if (Mathf.IsEqualApprox(newMaxHealth, _lastResolvedMaxHealth)) { return; }

        float previousMaxHealth = _lastResolvedMaxHealth;
        _lastResolvedMaxHealth = newMaxHealth;

        OnMaxHealthChanged.Invoke(newMaxHealth);

        if (ChangeHealthOnMaxChange)
        {
            float healthPercentage = previousMaxHealth > 0 ? _currentHealth / previousMaxHealth : 1f;
            SetHealth(newMaxHealth * healthPercentage, this, DamageKind.Rescale);
        }
        else
        {
            SetHealth(_currentHealth, this, DamageKind.Rescale);
        }
    }

    #endregion

    public Node GetUnderlyingNode()
    {
        return this;
    }

    #region Test Helpers
#if TOOLS
    internal void SetMaxHealthDefinitionForTesting(BaseFloatValueDefinition value) => _maxHealthDefinition = value;
#endif
    #endregion
}
