namespace Jmodot.Implementation.Visual.Animation.Sprite;

using System;
using System.Diagnostics.CodeAnalysis;
using Core.AI.BB;
using Core.Components;
using Core.Movement;
using Core.Visual.Animation.Sprite;
using Godot;
using Godot.Collections;
using Shared;
using Jmodot.Core.Shared.Attributes;

/// <summary>
/// Coordinates the high-level animation state (e.g. "run_left").
/// Combines a Base Name (State) with a Direction Suffix.
/// </summary>
[GlobalClass, Tool]
public partial class AnimationOrchestrator : Node, IAnimationOrchestrator, IComponent, IBlackboardProvider, IDirectionalResolutionSource
{
    /// <summary>
    /// Published in Phase 0 so states resolving the orchestrator through its interface do not
    /// depend on the entity root republishing it by hand.
    /// </summary>
    public (StringName Key, object Value)? Provision => this.PublishToBlackboard
        ? (AI.BB.BBDataSig.AnimationOrchestrator, this)
        : null;

    /// <summary>On: this is the entity's main animator, found by other components. Turn it off on any extra animator.</summary>
    [Export] public bool PublishToBlackboard { get; set; } = true;
    /// <summary>The animator node that plays the clips.</summary>
    [Export, RequiredExport] private Node _targetAnimatorNode = null!;
    /// <summary>The text between a clip name and its direction, as in run_down.</summary>
    [Export] public string DirectionSuffixSeparator { get; set; } = "_";

    // Helper resource to map Vector3 -> "left", "down_right", etc.
    // If null, direction logic is skipped.
    /// <summary>The directions the entity can face. Empty never changes which way it faces.</summary>
    [Export] public DirectionSet3D? DirectionSet { get; set; }

    /// <summary>The word added to a clip name for each direction, such as down. A direction takes the nearest entry.</summary>
    [Export]
    public Dictionary<Vector3, string> DirectionLabels { get; set; } = new()
    {
        { Vector3.Forward, "up" },
        { Vector3.Back, "down" },
        { Vector3.Right, "right" },
        { Vector3.Left, "left" },
        { new Vector3(1, 0, -1).Normalized(), "upRight" },
        { new Vector3(-1, 0, -1).Normalized(), "upLeft" },
        { new Vector3(1, 0, 1).Normalized(), "downRight" },
        { new Vector3(-1, 0, 1).Normalized(), "downLeft" }
    };

    /// <summary>
    /// What this entity's ART varies for one logical state — a second hurt clip, an equipment style.
    /// Each source contributes a component to the BASE name before direction is resolved, in
    /// ascending <see cref="AnimVariantSource.Order"/>. An animator with no clip for the varied name plays
    /// the one without variants. Unset (empty) leaves every base name exactly
    /// as the requesting state authored it. A collaborator pushing state reads the entry from this
    /// property after <c>_Ready</c>, never from the authored resource.
    /// </summary>
    [Export] public Array<AnimVariantSource> VariantSources { get; set; } = new();

    /// <summary>
    /// How <see cref="VariantSources"/> contributions are joined onto the base name. Unset (null)
    /// suffixes them with this orchestrator's own <see cref="DirectionSuffixSeparator"/>, so the
    /// varied stem and the direction suffix read alike. Ignored when no source contributes.
    /// </summary>
    [Export] public AnimationNamingConvention? NamingConvention { get; set; }

    private IAnimComponent _targetAnimator = null!;
    private float _requestedSpeed = 1f;
    // Set while the standing clip is fitted to a time window; it wins over the requested speed.
    private float? _fittedSpeed;
    private bool _frozen;

    /// <summary>
    /// The plain stem the requesting state asked for, before variation — "hurt", never "hurt_1".
    /// Kept separate from <see cref="BaseAnimName"/> so a direction change re-requests the SAME
    /// varied name instead of composing a variant on top of a variant. Null until some caller
    /// actually starts a clip: a direction update that arrives before any StartAnim (an overlay
    /// whose library carries only directional clips, facing its first SetDirection) has no stem to
    /// re-resolve, and treating the null as "idle" would demand a clip the animator may not carry.
    /// </summary>
    private StringName? _stemAnimName;

    // The stem as the art spells it, after variation: what every clip name is built from.
    private StringName _variedAnimName = "idle";
    private readonly System.Collections.Generic.Dictionary<StringName, StringName> _requestedNameByVaried = new();

    private SuffixNamingConvention? _defaultNamingConvention;
    private bool _rngDistributed;
    private bool _warnedMissingSeed;
    private bool _ownsVariantSources;

    public StringName BaseAnimName { get; private set; } = "idle";
    public string CurrentDirectionLabel { get; private set; } = "down";
    private Vector3 _facing = Vector3.Back;
    public Vector3 CurrentAnimationDirection => DirectionSet == null ? Vector3.Zero : _facing;

    // Rate-limit: warn once per missing animation key per orchestrator instance.
    // Without this, a stuck state polling for the missing clip would spam logs every physics tick.
    // Fully qualified to avoid colliding with Godot.Collections in the [Export] Dictionary above.
    private readonly System.Collections.Generic.HashSet<StringName> _warnedMissingAnims = new();

    public event Action<StringName> AnimStarted = delegate { };
    public event Action<StringName> AnimFinished = delegate { };
    public event Action<StringName> AnimStopped = delegate { };

    /// <inheritdoc />
    /// <remarks>
    /// Raised directly for a leaf target; for a target that resolves per-slave the composite's
    /// events are forwarded verbatim rather than re-raised, so a subscriber sees exactly one
    /// event per animator in both topologies.
    /// </remarks>
    public event Action<IAnimComponent, StringName?, DirectionalAnimRequest> DirectionalResolutionApplied = delegate { };

    public override void _EnterTree()
    {
        // Taken on entering the tree, so a sibling that is ready first can ask what is playing.
        if (_targetAnimator == null && _targetAnimatorNode is IAnimComponent animator)
        {
            _targetAnimator = animator;
        }
    }

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
        {
            return;
        }
        this.ValidateRequiredExports();
        OwnVariantSources();
        if (_targetAnimator == null)
        {
            JmoLogger.Error(this, $"Orchestrator '{Name}': Target is not an IAnimComponent.");
            SetProcess(false);
            return;
        }

        _requestedSpeed = _targetAnimator.GetSpeedScale();
        ApplyEffectiveSpeed();

        // Forward events
        this.BindWhileInTree<IAnimComponent, Action<StringName>>(_targetAnimator, OnTargetAnimStarted,
            static (animator, handler) => animator.AnimStarted += handler,
            static (animator, handler) => animator.AnimStarted -= handler);
        this.BindWhileInTree<IAnimComponent, Action<StringName>>(_targetAnimator, OnTargetAnimFinished,
            static (animator, handler) => animator.AnimFinished += handler,
            static (animator, handler) => animator.AnimFinished -= handler);
        this.BindWhileInTree<IAnimComponent, Action<StringName>>(_targetAnimator, OnTargetAnimStopped,
            static (animator, handler) => animator.AnimStopped += handler,
            static (animator, handler) => animator.AnimStopped -= handler);
        SubscribeTargetResolution();

        if (RequiresSeededRng())
        {
            // Deferred, so the entity root's own _Ready (which runs the component init pass) has
            // already had its chance. A silent miss here is the worst outcome available: every draw
            // would return row 0 and the entity would play variant 1 forever with no warning.
            Callable.From(VerifySeededRngArrived).CallDeferred();
        }
    }

    #region IComponent

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    /// <summary>
    /// Hands each <see cref="VariantSources"/> entry that names a seed-stream kind its per-entity
    /// <see cref="Core.Shared.IRng"/>. Never fails: an orchestrator whose art varies nothing has no
    /// blackboard dependency at all, and failing here would retract the Phase-0 provision every
    /// animated state resolves through.
    /// </summary>
    public bool Initialize(IBlackboard bb)
    {
        OwnVariantSources();
        var drawn = new System.Collections.Generic.HashSet<string>();
        for (var i = 0; i < VariantSources.Count; i++)
        {
            if (VariantSources[i] is not { RngSeedKind: { } kind } source)
            {
                continue;
            }

            // A stream is a function of the entity seed and its name, so a second source of one kind
            // needs a name of its own or it draws what the first draws.
            var stream = drawn.Add(kind) ? kind : $"{kind}:{i}";
            source.SetRng(EntityRngResolver.ResolveEntityScoped(bb, stream, this, ref _warnedMissingSeed));
        }

        _rngDistributed = true;
        IsInitialized = true;
        Initialized.Invoke();
        return true;
    }

    public void OnPostInitialize() { }

    #endregion

    // Variant sources carry per-entity state, and a scene's resources are shared by all its instances.
    private void OwnVariantSources()
    {
        if (_ownsVariantSources)
        {
            return;
        }

        _ownsVariantSources = true;
        var owned = new Array<AnimVariantSource>();
        foreach (var source in VariantSources)
        {
            owned.Add(source == null ? null! : (AnimVariantSource)source.Duplicate());
        }

        VariantSources = owned;
    }

    private bool RequiresSeededRng()
    {
        foreach (var source in VariantSources)
        {
            if (source?.RngSeedKind != null)
            {
                return true;
            }
        }
        return false;
    }

    private void VerifySeededRngArrived()
    {
        if (_rngDistributed)
        {
            return;
        }

        var message =
            $"Orchestrator '{Name}': a VariantSources entry needs a seeded RNG stream, but no entity "
            + "initialization pass reached this node, so no stream was ever handed to it. Every draw "
            + "would return row 0 and the entity would play its first variant forever. Mount this "
            + "orchestrator under an entity that runs EntityNodeComponentsInitializer, or clear "
            + "VariantSources.";
        JmoLogger.Error(this, message);
        throw new InvalidOperationException(message);
    }

    // Forwarding is gated on IDirectionalAnimTarget, not on IDirectionalResolutionSource: it must
    // pair with the UpdateAnim branch that DELEGATES resolution. A target that announces its own
    // resolution without owning it (a nested orchestrator — legal, since IAnimationOrchestrator
    // derives IAnimComponent) is still resolved by THIS class, so forwarding as well would fire
    // twice per resolution with two different facings.
    private void SubscribeTargetResolution()
    {
        if (!TargetOwnsResolution(out var source)) { return; }

        this.BindWhileInTree<IDirectionalResolutionSource, Action<IAnimComponent, StringName?, DirectionalAnimRequest>>(
            source, OnTargetResolutionApplied,
            static (resolver, handler) => resolver.DirectionalResolutionApplied += handler,
            static (resolver, handler) => resolver.DirectionalResolutionApplied -= handler);
    }

    private bool TargetOwnsResolution([NotNullWhen(true)] out IDirectionalResolutionSource? source)
    {
        source = _targetAnimator as IDirectionalResolutionSource;
        return source != null && _targetAnimator is IDirectionalAnimTarget;
    }

    private void OnTargetResolutionApplied(IAnimComponent animator, StringName? resolvedName, DirectionalAnimRequest request)
        => DirectionalResolutionApplied.Invoke(animator, resolvedName, request);

    private void OnTargetAnimStarted(StringName n) => AnimStarted.Invoke(n);
    private void OnTargetAnimFinished(StringName n)
    {
        // Before the listeners run, so a fit one of them starts is not ended here.
        if (_fittedSpeed != null && GetBaseAnimName(n) == BaseAnimName) { EndAnimFit(); }
        AnimFinished.Invoke(n);
    }
    private void OnTargetAnimStopped(StringName n) => AnimStopped.Invoke(n);

    /// <summary>
    /// Updates the direction. Triggers a smooth update to preserve animation time.
    /// </summary>
    public void SetDirection(Vector3 direction)
    {
        if (direction.IsZeroApprox()) { return; }
        if (DirectionSet == null) { return; }

        var closestDir = DirectionSet.GetClosestDirection(direction);
        if (closestDir.IsZeroApprox()) { return; } // DirectionSet not yet initialized or empty
        // A lookup answers for the usual key; only a hand-typed one needs the walk, and this runs per tick.
        var newLabel = DirectionLabels.TryGetValue(closestDir, out var exact) ? exact : FindNearestLabel(closestDir);
        if (newLabel == null)
        {
            JmoLogger.Error(this, $"Direction Labels is empty, so direction '{closestDir}' has no name.");
            return;
        }

        _facing = closestDir;
        if (newLabel != CurrentDirectionLabel)
        {
            CurrentDirectionLabel = newLabel;

            // No clip has been started on this animator yet — record the direction for the first
            // StartAnim's composition and stop. Re-requesting the default stem would demand
            // "idle" from charge-only overlay libraries.
            if (_stemAnimName == null) { return; }

            bool wasNotPlaying = !IsPlaying();
            // The stem, not the varied name, which would compose "hurt_1_2" on the next entry.
            UpdateAnim(_stemAnimName, AnimUpdateMode.MaintainTime);
            if (wasNotPlaying && IsPlaying())
            {
                // Animation had completed (e.g., charge form fully formed).
                // UpdateAnim restarted it for the new direction — seek to end
                // to preserve the "completed" visual state.
                // IsPlaying() recheck: UpdateAnim no-ops if neither finalName nor
                // the bare stem resolves on the target animator, leaving no current
                // clip — GetCurrAnimationLength() would then error.
                SeekPos(GetCurrAnimationLength(), true);
            }
        }
    }

    // Nearest, not exact: a hand-typed key differs from the set's vector in its last digits.
    private string? FindNearestLabel(Vector3 direction)
    {
        string? nearest = null;
        var best = float.MinValue;
        foreach (var (key, label) in DirectionLabels)
        {
            var dot = key.Normalized().Dot(direction);
            if (dot > best)
            {
                best = dot;
                nearest = label;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Sets the base state (e.g., "run", "attack"). Triggers a hard reset of the animation.
    /// </summary>
    public void StartAnim(StringName baseName)
    {
        UpdateAnim(baseName, AnimUpdateMode.Reset);
    }

    /// <inheritdoc />
    public void StartAnimOverDuration(StringName baseName, float seconds)
    {
        StartAnim(baseName);
        if (ResolvePlayableAnimation() == null) { return; }

        var length = IsPlaying() ? GetCurrAnimationLength() : 0f;
        var fits = float.IsFinite(seconds) && seconds > 0f && length > 0f;
        _fittedSpeed = fits ? length / seconds : 1f;
        ApplyEffectiveSpeed();
    }

    /// <inheritdoc />
    public void EndAnimFit()
    {
        if (_fittedSpeed == null) { return; }

        _fittedSpeed = null;
        ApplyEffectiveSpeed();
    }

    public void UpdateAnim(StringName baseName, AnimUpdateMode mode = AnimUpdateMode.MaintainTime)
    {
        // Recompose on a hard entry or a new stem; hold the standing variant through a
        // MaintainTime re-request of the stem already playing (a direction change), because a
        // fresh draw there would swap the clip mid-play. With VariantSources empty the composed
        // name IS the stem, so this is byte-identical to the old unconditional assignment.
        bool stemChanged = baseName != _stemAnimName;
        _stemAnimName = baseName;
        BaseAnimName = baseName;
        if (stemChanged || mode == AnimUpdateMode.Reset)
        {
            EndAnimFit();
            _variedAnimName = AnimationBaseNameComposer.Compose(baseName, VariantSources, ActiveNamingConvention());
            _requestedNameByVaried[_variedAnimName] = baseName;
        }

        var finalName = DirectionalClipResolver.BuildFinalName(_variedAnimName, ActiveDirectionLabel(), DirectionSuffixSeparator);

        // Composite targets resolve per-slave (each slave degrades under its own policy), so
        // delegate the fan-out rather than pushing one pre-resolved name through partial-match.
        if (_targetAnimator is IDirectionalAnimTarget directional)
        {
            var request = BuildDirectionalRequest();
            bool masterResolved = (mode == AnimUpdateMode.Reset || !IsPlaying())
                ? directional.StartAnimDirectional(request)
                : directional.UpdateAnimDirectional(request, mode);
            if (!masterResolved)
            {
                HandleMissingAnimation(finalName);
            }
            return;
        }

        // A leaf target resolves once and announces it here; the composite branch above forwards
        // its own per-slave events instead, so exactly one event fires per animator either way.
        var playable = ResolvePlayableAnimation();
        if (playable == null)
        {
            DirectionalResolutionApplied.Invoke(_targetAnimator, null, BuildDirectionalRequest());
            HandleMissingAnimation(finalName);
            return;
        }

        if (mode == AnimUpdateMode.Reset || !IsPlaying())
        {
            _targetAnimator.StartAnim(playable);
        }
        else
        {
            _targetAnimator.UpdateAnim(playable, mode);
        }

        DirectionalResolutionApplied.Invoke(_targetAnimator, playable, BuildDirectionalRequest());
    }

    /// <summary>
    /// The clip the standing request plays on the target animator: exact direction, else the nearest one,
    /// else the undirected clip, and the same again without the art's variants. Null when there is none.
    /// </summary>
    private StringName? ResolvePlayableAnimation()
        => DirectionalClipResolver.Resolve(
            _targetAnimator.HasAnimation, BuildDirectionalRequest(), SlotFallbackPolicy.NearestDirectional);

    /// <inheritdoc />
    /// <remarks>
    /// The orchestrator's directional state is STANDING, not per-event: the base name and the current
    /// facing are live properties it keeps between resolutions, so the answer is simply the request it
    /// would build right now. Only the pre-<c>_Ready</c> window — before its target animator resolves —
    /// has nothing to report.
    /// </remarks>
    public bool TryGetLastResolution(out DirectionalAnimRequest request)
    {
        request = default;
        if (_targetAnimator == null) { return false; }

        request = BuildDirectionalRequest();
        return true;
    }

    /// <inheritdoc />
    public void ReplayResolutions(Action<IAnimComponent, StringName?, DirectionalAnimRequest> listener)
    {
        if (_targetAnimator == null || _requestedNameByVaried.Count == 0) { return; }

        if (TargetOwnsResolution(out var source))
        {
            source.ReplayResolutions(listener);
            return;
        }

        listener(_targetAnimator, ResolvePlayableAnimation(), BuildDirectionalRequest());
    }

    private DirectionalAnimRequest BuildDirectionalRequest()
    {
        return new DirectionalAnimRequest(
            _variedAnimName,
            ActiveDirectionLabel(),
            CurrentAnimationDirection,
            DirectionLabels,
            DirectionSuffixSeparator,
            BaseAnimName);
    }

    // When DirectionSet is null the orchestrator plays undirected: no label, and a zero facing so
    // the resolver's nearest-directional tier is skipped — mirroring the old BuildFinalName gate.
    // Built from DirectionSuffixSeparator rather than the "_" SuffixNamingConvention default so an
    // orchestrator authored with a different separator composes variants and direction alike.
    private AnimationNamingConvention ActiveNamingConvention()
        => NamingConvention ?? (_defaultNamingConvention ??= new SuffixNamingConvention { Separator = DirectionSuffixSeparator });

    private string ActiveDirectionLabel() => DirectionSet == null ? string.Empty : CurrentDirectionLabel;

    /// <summary>
    /// Last-resort handling when no clip resolves for the request. Warns once, then synthesizes a
    /// deferred AnimFinished so a state machine gating its exit on AnimFinished
    /// degrades to "zero-length clip completed" instead of hanging forever. Deferred — not synchronous —
    /// to match the engine's always-async animation_finished and to fire after a caller that subscribes
    /// to AnimFinished immediately *after* calling StartAnim within the same frame.
    /// </summary>
    private void HandleMissingAnimation(StringName finalName)
    {
        WarnMissingAnimationOnce(finalName, _variedAnimName);
        // A method call, not a lambda: Godot drops it when this node is freed first.
        CallDeferred(MethodName.FinishMissingAnimation, finalName);
    }

    private void FinishMissingAnimation(StringName finalName) => AnimFinished.Invoke(finalName);

    private void WarnMissingAnimationOnce(StringName finalName, StringName baseName)
    {
        if (!_warnedMissingAnims.Add(baseName))
        {
            return;
        }

        var tried = baseName == BaseAnimName ? $"'{baseName}'" : $"'{baseName}' and '{BaseAnimName}'";
        JmoLogger.Warning(this,
            $"Animation not found on target animator: tried '{finalName}' (directional) and {tried} (base). "
            + "A zero-length AnimFinished is synthesized so AnimFinished-gated states complete instantly "
            + "(no stall), but the sprite freezes on its previous clip. Author the clip or retune the "
            + "state's AnimationName export.");
    }

    /// <summary>
    /// True if <see cref="UpdateAnim"/>/<see cref="StartAnim"/> would resolve a playable clip for
    /// <paramref name="baseName"/> — i.e. the SAME <see cref="DirectionalClipResolver"/> three-tier
    /// degradation the play path uses (exact directional → nearest directional → bare base name),
    /// not just the exact directional name. A stricter gate here would report "no animation" for a
    /// bare-named clip the play path would happily start, wrongly skipping it (e.g. a body's
    /// "spawn" clip authored without directional variants). A base the entity varies through
    /// <see cref="VariantSources"/> counts when any one of its varied names resolves, since the play
    /// path would compose that name.
    /// </summary>
    public bool HasAnimationBase(StringName baseName) => FindClip(baseName) != null;

    // The clip a question about baseName is about: the one the name being played resolves to, else
    // the bare name, else the first variant that has art.
    private StringName? FindClip(StringName baseName)
    {
        if (baseName == BaseAnimName && ResolvePlayableAnimation() is { } standing) { return standing; }

        foreach (var name in AnimationBaseNameComposer.PossibleNames(baseName, VariantSources, ActiveNamingConvention()))
        {
            if (ResolveClip(name) is { } clip) { return clip; }
        }

        return null;
    }

    private StringName? ResolveClip(StringName stem)
    {
        return DirectionalClipResolver.Resolve(
            HasAnimation,
            stem,
            ActiveDirectionLabel(),
            CurrentAnimationDirection,
            DirectionLabels,
            DirectionSuffixSeparator,
            SlotFallbackPolicy.NearestDirectional);
    }

    /// <inheritdoc />
    public StringName GetBaseAnimName(StringName finalName)
    {
        // The standing clip itself first, so a request whose own name ends in a direction word is not cut.
        if (finalName == _variedAnimName && _requestedNameByVaried.TryGetValue(finalName, out var standing))
        {
            return standing;
        }

        // The bare name played for a variant with no art is not cut either.
        if (finalName == BaseAnimName) { return finalName; }

        var varied = DirectionalClipResolver.StripDirectionLabel(finalName, DirectionLabels, DirectionSuffixSeparator);
        if (_requestedNameByVaried.TryGetValue(varied, out var requested)
            || _requestedNameByVaried.TryGetValue(finalName, out requested))
        {
            return requested;
        }

        return AnimationBaseNameComposer.FindBaseName(varied, VariantSources, ActiveNamingConvention()) ?? varied;
    }

    // --- IAnimComponent Pass-through ---

    /// <summary>
    /// Stops the target animator AND retires the standing stem. Retiring it is the load-bearing half:
    /// <see cref="SetDirection"/> re-requests the stem so the new facing resolves a clip, so a stem
    /// that outlives its stop makes the very next facing change restart the stopped clip — and,
    /// because nothing was playing, seek it to its final frame. On a transient overlay (a charge
    /// telegraph on a body that is still turning) that reads as a visual that will not go away.
    /// A clip that ends on its OWN keeps its stem: only an explicit stop retires it.
    /// </summary>
    public void StopAnim()
    {
        _stemAnimName = null;
        EndAnimFit();
        _targetAnimator.StopAnim();
    }

    public void PauseAnim() => _targetAnimator.PauseAnim();

    // UpdateAnim is now implemented above
    // public void UpdateAnim(StringName name) => StartAnim(name);
    public bool IsPlaying() => _targetAnimator.IsPlaying();
    public bool HasAnimation(StringName name) => _targetAnimator.HasAnimation(name);
    public void SeekPos(float time, bool updateNow = true) => _targetAnimator.SeekPos(time, updateNow);
    public StringName GetCurrAnimation() => _targetAnimator.GetCurrAnimation();
    public float GetCurrAnimationLength() => _targetAnimator.GetCurrAnimationLength();
    public float GetAnimationLength(StringName animName) => _targetAnimator.GetAnimationLength(animName);
    public float GetAnimationLengthBase(StringName baseName) => GetAnimationLength(FindClip(baseName) ?? baseName);
    public float GetCurrAnimationPosition() => _targetAnimator.GetCurrAnimationPosition();
    /// <inheritdoc />
    public bool IsFrozen => _frozen;

    /// <inheritdoc />
    public void SetFrozen(bool frozen)
    {
        _frozen = frozen;
        ApplyEffectiveSpeed();
    }
    public float GetSpeedScale() => _fittedSpeed ?? _requestedSpeed;
    public void SetSpeedScale(float speedScale)
    {
        _requestedSpeed = speedScale;
        ApplyEffectiveSpeed();
    }
    private void ApplyEffectiveSpeed()
    {
        if (_targetAnimator == null || !GodotObject.IsInstanceValid(_targetAnimator.GetUnderlyingNode())) { return; }
        _targetAnimator.SetSpeedScale(_frozen ? 0f : _fittedSpeed ?? _requestedSpeed);
    }
    public string[] GetAnimationList() => _targetAnimator?.GetAnimationList() ?? [];

    public bool IsAnimationLooping(StringName baseName)
        => _targetAnimator.IsAnimationLooping(FindClip(baseName) ?? baseName);

    public Node GetUnderlyingNode() => this;

    public override string[] _GetConfigurationWarnings()
        => [.. base._GetConfigurationWarnings() ?? [], .. ConfigWarnings.SetupFaults(this), .. UnlabelledDirections()];

    private System.Collections.Generic.IEnumerable<string> UnlabelledDirections()
    {
        if (DirectionSet == null) { yield break; }

        foreach (var direction in DirectionSet.Directions)
        {
            var labelled = false;
            foreach (var key in DirectionLabels.Keys)
            {
                labelled |= key.Normalized().DistanceTo(direction) < 0.01f;
            }

            if (!labelled)
            {
                yield return $"Direction {direction} has no label in Direction Labels, so it takes the nearest one.";
            }
        }
    }

    /// <summary>
    /// Each animation library on the target animator, with the clip it holds for <paramref name="baseName"/> in any
    /// direction, else null. It reads the libraries themselves, so it answers in the editor, where no animator is bound.
    /// Empty for an animator that is not an <see cref="AnimationPlayer"/>.
    /// </summary>
    internal System.Collections.Generic.IEnumerable<(StringName Library, Animation? Clip)> ClipsByLibrary(StringName baseName)
    {
        if (_targetAnimatorNode is not AnimationPlayer player) { yield break; }

        foreach (var name in player.GetAnimationLibraryList())
        {
            yield return (name, FindIn(player.GetAnimationLibrary(name), baseName));
        }
    }

    private Animation? FindIn(AnimationLibrary library, StringName baseName)
    {
        foreach (var stem in AnimationBaseNameComposer.PossibleNames(baseName, VariantSources, ActiveNamingConvention()))
        {
            if (library.HasAnimation(stem)) { return library.GetAnimation(stem); }
            if (DirectionSet == null) { continue; }

            foreach (var label in DirectionLabels.Values)
            {
                StringName directed = $"{stem}{DirectionSuffixSeparator}{label}";
                if (library.HasAnimation(directed)) { return library.GetAnimation(directed); }
            }
        }

        return null;
    }

    #region Test Helpers
#if TOOLS
    // Substitutes the animator _Ready would have resolved, so a case can drive the orchestrator's
    // own resolution and stem logic against a double without a scene. Compiler-checked, unlike the
    // reflection this replaces: renaming the field breaks the build rather than the run.
    internal void SetTargetAnimator(IAnimComponent animator)
    {
        _targetAnimator = animator;
        _requestedSpeed = animator.GetSpeedScale();
        ApplyEffectiveSpeed();
    }
#endif
    #endregion
}
