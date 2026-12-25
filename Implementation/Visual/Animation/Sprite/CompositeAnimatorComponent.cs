namespace Jmodot.Implementation.Visual.Animation.Sprite;

using Godot;
using System.Collections.Generic;
using System;
using System.Linq;
using Core.Visual.Animation.Sprite;
using Shared;

/// <summary>
/// Acts as a single Animator but broadcasts commands to a dynamic list of children.
/// Handles time synchronization, ensuring "Slave" animators match the "Master" (Body).
/// </summary>
[GlobalClass, Tool]
public partial class CompositeAnimatorComponent : Node, IAnimComponent, IDirectionalAnimTarget, IDirectionalResolutionSource
{
    /// <summary>
    /// If true, automatically finds and registers all IAnimComponent children on _Ready.
    /// Useful for simple "Plug and Play" setups (e.g. Snowball) without a VisualComposer.
    /// </summary>
    [Export] public bool AutoFindChildren { get; set; } = false;

    /// <summary>
    /// Optional: Manually assign the Master Animator (Time Source) in the editor.
    /// If set, this animator will dictate the duration/seek of the composite.
    /// </summary>
    [Export] public Node? MasterAnimatorNode { get; set; }

    private readonly List<IAnimComponent> _activeAnimators = new();
    private IAnimComponent? _masterAnimator; // The time source (e.g. Body)

    // Every registered animator is hooked, so a clip a part plays on its own (a blink) reaches the listeners.
    private readonly Dictionary<IAnimComponent, Action<StringName>> _childStartHandlers = new();
    private readonly Dictionary<IAnimComponent, Action<StringName>> _childFinishHandlers = new();

    // The clip each part was last handed. While the master holds one, a part on its own handed clip follows the
    // master, which reports for both, whatever the two clips are called.
    private readonly Dictionary<IAnimComponent, StringName> _handedClips = new();

    // Per-animator directional fallback policy. Absent entry (or a legacy StartAnim caller)
    // defaults to NearestDirectional.
    private readonly Dictionary<IAnimComponent, SlotFallbackPolicy> _policies = new();

    private StringName _lastRequestedAnim = "";

    // The last DIRECTIONAL request, retained so a late-registering slave can re-resolve it under
    // its own policy and pop in mid-animation. Null after a legacy StartAnim/UpdateAnim, which
    // supersedes any directional request and falls back to exact-name catch-up.
    private DirectionalAnimRequest? _lastDirectionalRequest;

    private float _currentSpeedScale = 1.0f;

    public event Action<StringName> AnimStarted = delegate { };
    public event Action<StringName> AnimFinished = delegate { };
    public event Action<StringName> AnimStopped = delegate { };

    /// <inheritdoc />
    /// <remarks>Fires once per registered animator on every directional fan-out.</remarks>
    public event Action<IAnimComponent, StringName?, DirectionalAnimRequest> DirectionalResolutionApplied = delegate { };
    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { return; }
        // 1. Register Manual Master
        if (MasterAnimatorNode != null)
        {
            if (MasterAnimatorNode is IAnimComponent masterAnim)
            {
                RegisterAnimator(masterAnim, isMaster: true);
            }
            else
            {
                JmoLogger.Error(this, $"Assigned MasterAnimatorNode '{MasterAnimatorNode.Name}' is not an IAnimComponent.");
            }
        }

        // 2. Auto-Discovery
        if (AutoFindChildren)
        {
            // Use NodeExts to find all children implementing IAnimComponent
            var children = this.GetChildrenOfInterface<IAnimComponent>(includeSubChildren: true);
            foreach (var child in children)
            {
                // Don't register self if we somehow found ourselves (unlikely with GetChildren, but safe)
                if (ReferenceEquals(child, this)) { continue; }

                // Don't re-register the master we just added
                if (_activeAnimators.Contains(child)) { continue; }

                RegisterAnimator(child, isMaster: false);
            }
        }
    }

    /// <summary>
    /// Adds an animator to the composite.
    /// </summary>
    /// <param name="animator">The component to control.</param>
    /// <param name="isMaster">If true, this animator dictates timing (duration/seek).</param>
    /// <param name="policy">How this animator degrades when it lacks the exact directional clip.</param>
    public void RegisterAnimator(IAnimComponent animator, bool isMaster = false, SlotFallbackPolicy policy = SlotFallbackPolicy.NearestDirectional)
    {
        // Prevent self-registration which causes infinite recursion loops
        if (ReferenceEquals(animator, this))
        {
            return;
        }

        if (_activeAnimators.Contains(animator))
        {
            // Already hooked — if re-registering as master, just swap the pointer.
            // Per-child hooks are independent of master status.
            if (isMaster)
            {
                _masterAnimator = animator;
            }
            _policies[animator] = policy;
            return;
        }

        _activeAnimators.Add(animator);
        _policies[animator] = policy;
        HookChildEvents(animator);

        if (isMaster)
        {
            // Warn when a second animator claims master via a genuine SyncMode=Master
            // claim (not via the legacy default-adoption path, which has been removed).
            // Two real master claims is a config bug — surface it.
            if (_masterAnimator != null && !ReferenceEquals(_masterAnimator, animator))
            {
                JmoLogger.Warning(this, $"RegisterAnimator: second master claimed by '{((Node)animator).Name}'; replacing existing master '{((Node)_masterAnimator).Name}'. Check for two slots with SyncMode=Master.");
            }
            _masterAnimator = animator;
        }
        // Non-master registrations no longer adopt a placeholder master. The previous
        // `else if (_masterAnimator == null) _masterAnimator = animator;` triggered a
        // false-positive "second master claimed" warning whenever a real Master slot
        // (e.g. Body, equipped via the deferred default-equip pass) registered after
        // an early Slave registration (e.g. Left Hand, equipped synchronously by
        // HandMovementComponent._Ready). _masterAnimator staying null is safe — every
        // read is null-guarded (?.HasAnimation, SyncChildToMaster early-return).

        // Apply current state to new child
        animator.SetSpeedScale(_currentSpeedScale);

        // Empty after a stop, so a late child does not bring the stopped clip back.
        if (string.IsNullOrEmpty(_lastRequestedAnim)) { return; }

        // Catch up the late-registering child. Prefer re-resolving the last directional request
        // under THIS animator's policy (so a hand equipped mid-run pops in time-synced, or hides
        // if its art can't serve the facing); fall back to the legacy exact-name catch-up when the
        // last request was a plain StartAnim.
        if (_lastDirectionalRequest is { } request)
        {
            var resolved = ResolveFor(animator, request);
            NoteHanded(animator, resolved);
            if (resolved != null)
            {
                animator.StartAnim(resolved);
                SyncChildToMaster(animator);
            }
            else if (animator.IsPlaying())
            {
                animator.StopAnim();
            }
            DirectionalResolutionApplied.Invoke(animator, resolved, request);
        }
        else if (animator.HasAnimation(_lastRequestedAnim))
        {
            NoteHanded(animator, _lastRequestedAnim);
            animator.StartAnim(_lastRequestedAnim);
            SyncChildToMaster(animator);
        }
    }

    /// <summary>
    /// Removes an animator from the composite.
    /// </summary>
    /// <param name="animator">The component to remove.</param>
    /// <param name="stopFirst">
    /// When true (default), <see cref="IAnimComponent.StopAnim"/> is called on the
    /// animator before removal. When false, the caller is responsible for the
    /// animator's playback state — used by <c>VisualSlot.ClearInstance</c> because
    /// the animator's underlying node is about to be <c>QueueFree</c>'d and
    /// touching it with <c>StopAnim</c> is wasteful (and fragile if <c>StopAnim</c>
    /// emits signals synchronously during teardown).
    /// </param>
    /// <param name="warnOnMasterLoss">
    /// When true (default), emits a warning if removing this animator leaves the
    /// composite empty. Pass false from contexts that expect an immediate re-register
    /// (e.g. <c>VisualSlot.ClearInstance</c> during a <c>Push</c>) — the transient
    /// empty state is a normal swap artifact and the warning would be noise.
    /// </param>
    public void UnregisterAnimator(IAnimComponent animator, bool stopFirst = true, bool warnOnMasterLoss = true)
    {
        if (!_activeAnimators.Remove(animator)) { return; }

        _policies.Remove(animator);
        _handedClips.Remove(animator);
        UnhookChildEvents(animator);

        if (stopFirst) { animator.StopAnim(); }

        if (ReferenceEquals(_masterAnimator, animator))
        {
            // Master removed → stay masterless. Do NOT adopt a surviving slave via
            // FirstOrDefault(): that is the same "adopt-first-arrival as placeholder
            // master" anti-pattern removed on the RegisterAnimator side. A slave silently
            // promoted to master trips the "second master claimed" warning when the real
            // Master slot re-registers after an item swap (Push/Equip on the master slot),
            // and makes composite timing scene-order dependent. Every read takes a missing master,
            // so null is safe until a genuine Master claims.
            _masterAnimator = null;
            if (warnOnMasterLoss)
            {
                JmoLogger.Warning(this, "Master animator unregistered; composite has no master. Any part that has a clip answers for it until a Master registers.");
            }
        }
    }

    private void HookChildEvents(IAnimComponent animator)
    {
        Action<StringName> onStart = name => OnChildAnimStarted(animator, name);
        Action<StringName> onFinish = name => OnChildAnimFinished(animator, name);
        animator.AnimStarted += onStart;
        animator.AnimFinished += onFinish;
        _childStartHandlers[animator] = onStart;
        _childFinishHandlers[animator] = onFinish;
    }

    private void UnhookChildEvents(IAnimComponent animator)
    {
        if (_childStartHandlers.TryGetValue(animator, out var onStart))
        {
            animator.AnimStarted -= onStart;
            _childStartHandlers.Remove(animator);
        }
        if (_childFinishHandlers.TryGetValue(animator, out var onFinish))
        {
            animator.AnimFinished -= onFinish;
            _childFinishHandlers.Remove(animator);
        }
    }

    private void OnChildAnimStarted(IAnimComponent child, StringName name)
    {
        if (!FollowsMaster(child, name)) { AnimStarted.Invoke(name); }
    }

    private void OnChildAnimFinished(IAnimComponent child, StringName name)
    {
        if (!FollowsMaster(child, name)) { AnimFinished.Invoke(name); }
    }

    private bool FollowsMaster(IAnimComponent child, StringName name)
        => _masterAnimator != null && !ReferenceEquals(child, _masterAnimator)
           && _handedClips.ContainsKey(_masterAnimator)
           && _handedClips.TryGetValue(child, out var handed) && handed == name;

    // Noted before the part is told to play, because it can report its start from inside that call.
    private void NoteHanded(IAnimComponent animator, StringName? clip)
    {
        if (clip == null) { _handedClips.Remove(animator); }
        else { _handedClips[animator] = clip; }
    }

    // Noted before any part plays, so that a part ahead of the master in the list follows it too.
    private void NoteMasterAnswer(StringName? clip)
    {
        if (_masterAnimator != null) { NoteHanded(_masterAnimator, clip); }
    }

    // --- IAnimComponent Implementation ---

    public void StartAnim(StringName animName)
    {
        // A plain (pre-resolved) call supersedes any directional request; clear it so late
        // registrations use exact-name catch-up rather than re-resolving a stale request.
        _lastDirectionalRequest = null;
        _lastRequestedAnim = animName;
        NoteMasterAnswer(_masterAnimator?.HasAnimation(animName) == true ? animName : null);

        foreach (var anim in _activeAnimators)
        {
            // Partial Match Logic: Only play if the component actually has the animation.
            // This allows "Face" to have unique anims that "Body" ignores.
            if (anim.HasAnimation(animName))
            {
                NoteHanded(anim, animName);
                anim.StartAnim(animName);
            }
        }
    }

    public void UpdateAnim(StringName animName, AnimUpdateMode mode = AnimUpdateMode.MaintainTime)
    {
        _lastDirectionalRequest = null;
        _lastRequestedAnim = animName;
        NoteMasterAnswer(_masterAnimator?.HasAnimation(animName) == true ? animName : null);

        foreach (var anim in _activeAnimators)
        {
            if (anim.HasAnimation(animName))
            {
                NoteHanded(anim, animName);
                anim.UpdateAnim(animName, mode);
            }
        }
    }

    // --- IDirectionalAnimTarget Implementation ---

    public bool StartAnimDirectional(DirectionalAnimRequest request) => FanOutDirectional(request, isUpdate: false, AnimUpdateMode.Reset);

    public bool UpdateAnimDirectional(DirectionalAnimRequest request, AnimUpdateMode mode) => FanOutDirectional(request, isUpdate: true, mode);

    /// <inheritdoc />
    /// <remarks>
    /// Answers from the retained directional request — the same state a late-registering slave
    /// re-resolves from — so it goes false again after a legacy StartAnim/UpdateAnim supersedes it,
    /// exactly as slave catch-up does. A stop keeps it, because the facing is still known.
    /// </remarks>
    public bool TryGetLastResolution(out DirectionalAnimRequest request)
    {
        request = _lastDirectionalRequest ?? default;
        return _lastDirectionalRequest.HasValue;
    }

    /// <inheritdoc />
    public void ReplayResolutions(Action<IAnimComponent, StringName?, DirectionalAnimRequest> listener)
    {
        if (_lastDirectionalRequest is not { } request) { return; }

        foreach (var anim in _activeAnimators)
        {
            listener(anim, ResolveFor(anim, request), request);
        }
    }

    private StringName? ResolveFor(IAnimComponent animator, DirectionalAnimRequest request)
    {
        var policy = _policies.TryGetValue(animator, out var p) ? p : SlotFallbackPolicy.NearestDirectional;
        return DirectionalClipResolver.Resolve(animator.HasAnimation, in request, policy);
    }

    /// <summary>
    /// Resolves the request per-animator under each one's <see cref="SlotFallbackPolicy"/> and
    /// plays the resolved clip (or hides the animator via StopAnim when nothing resolves — but
    /// only if it IsPlaying, to avoid AnimStopped spam). Returns whether the MASTER resolved,
    /// or with no master whether any animator did. Keeps <c>_lastRequestedAnim</c> coherent for legacy
    /// readers: the master's resolved name, or the built final name if the master didn't resolve.
    /// </summary>
    private bool FanOutDirectional(DirectionalAnimRequest request, bool isUpdate, AnimUpdateMode mode)
    {
        _lastDirectionalRequest = request;

        var masterResolvedName = _masterAnimator == null ? null : ResolveFor(_masterAnimator, request);
        NoteMasterAnswer(masterResolvedName);

        var anyResolved = false;
        foreach (var anim in _activeAnimators)
        {
            var resolved = ReferenceEquals(anim, _masterAnimator) ? masterResolvedName : ResolveFor(anim, request);
            anyResolved |= resolved != null;
            NoteHanded(anim, resolved);

            if (resolved == null)
            {
                if (anim.IsPlaying()) { anim.StopAnim(); }
            }
            else
            {
                if (isUpdate) { anim.UpdateAnim(resolved, mode); }
                else { anim.StartAnim(resolved); }
            }
            DirectionalResolutionApplied.Invoke(anim, resolved, request);
        }

        _lastRequestedAnim = masterResolvedName
            ?? DirectionalClipResolver.BuildFinalName(request.BaseName, request.DirectionLabel, request.Separator);
        return _masterAnimator != null ? masterResolvedName != null : anyResolved;
    }

    private void SyncChildToMaster(IAnimComponent child)
    {
        if (_masterAnimator == null || child == _masterAnimator) { return; }
        if (!_masterAnimator.IsPlaying()) { return; }

        float norm = GetMasterNormalizedTime();
        float childLen = child.GetCurrAnimationLength();

        if (childLen > 0)
        {
            child.SeekPos(norm * childLen);
        }
    }

    private float GetMasterNormalizedTime()
    {
        if (_masterAnimator != null && _masterAnimator.GetCurrAnimationLength() > 0)
        {
            return _masterAnimator.GetCurrAnimationPosition() / _masterAnimator.GetCurrAnimationLength();
        }
        return 0f;
    }

    public void StopAnim()
    {
        // Forward the master's anim name (or empty if no master) so listeners
        // mirror parity with AnimStarted's name semantics. Each child animator
        // also fires its own AnimStopped via its concrete IAnimComponent impl —
        // this composite-level event is the aggregate signal external listeners
        // (e.g. an AnimationVisibilityCoordinator wired to the composite) use.
        var stoppedAnim = _masterAnimator?.GetCurrAnimation() ?? new StringName(string.Empty);
        _lastRequestedAnim = "";
        _handedClips.Clear();
        _activeAnimators.ForEach(a => a.StopAnim());
        AnimStopped.Invoke(stoppedAnim);
    }
    public void PauseAnim() => _activeAnimators.ForEach(a => a.PauseAnim());

    public void SetSpeedScale(float scale)
    {
        _currentSpeedScale = scale;
        _activeAnimators.ForEach(a => a.SetSpeedScale(scale));
    }

    /// <summary>
    /// True when the MASTER animator has this animation. The master defines the composite's
    /// animation set. With no master, true when any registered animator has it.
    /// </summary>
    /// <remarks>
    /// Under a master, slave-only animations (e.g., an overlay hat flip) return false here. Use
    /// <see cref="HasAnimationAnywhere"/> if you need "any registered animator has it".
    /// </remarks>
    public bool HasAnimation(StringName animName) =>
        _masterAnimator?.HasAnimation(animName) ?? HasAnimationAnywhere(animName);

    /// <summary>
    /// True iff ANY registered animator (master or slave) has this animation.
    /// Use this when you want to know if <see cref="StartAnim"/> would produce
    /// any visible play — since StartAnim uses partial-match semantics.
    /// </summary>
    public bool HasAnimationAnywhere(StringName animName)
    {
        foreach (var anim in _activeAnimators)
        {
            if (anim.HasAnimation(animName)) { return true; }
        }
        return false;
    }

    public bool IsPlaying() => _masterAnimator?.IsPlaying() ?? _activeAnimators.Exists(a => a.IsPlaying());
    public StringName GetCurrAnimation() => _lastRequestedAnim;
    public float GetSpeedScale() => _currentSpeedScale;
    public Node GetUnderlyingNode() => this;

    // The master answers. With no master, the first part that plays, or that has the clip, answers.
    private IAnimComponent? PlayingLead => _masterAnimator ?? _activeAnimators.Find(a => a.IsPlaying());
    private IAnimComponent? LeadFor(StringName animName) => _masterAnimator ?? _activeAnimators.Find(a => a.HasAnimation(animName));

    public float GetCurrAnimationLength() => PlayingLead?.GetCurrAnimationLength() ?? 0f;
    public float GetAnimationLength(StringName animName) => LeadFor(animName)?.GetAnimationLength(animName) ?? 0f;
    public float GetCurrAnimationPosition() => PlayingLead?.GetCurrAnimationPosition() ?? 0f;

    /// <summary>
    /// Seeks the master to <paramref name="time"/> and syncs every slave proportionally.
    /// Interprets <paramref name="time"/> as a position in the MASTER's animation, or in the first
    /// playing part's when there is no master.
    /// A slave whose animation length differs is seeked to the equivalent normalized
    /// position in its own animation — preserving the master/slave time-sync invariant
    /// across hotswap (e.g., sword → lance with different animation durations).
    /// </summary>
    public void SeekPos(float time, bool update = true)
    {
        if (PlayingLead is not { } lead) { return; }

        lead.SeekPos(time, update);

        float leadLen = lead.GetCurrAnimationLength();
        if (leadLen <= 0f) { return; }
        float norm = time / leadLen;

        foreach (var anim in _activeAnimators)
        {
            if (ReferenceEquals(anim, lead)) { continue; }
            float childLen = anim.GetCurrAnimationLength();
            if (childLen > 0f) { anim.SeekPos(norm * childLen, update); }
        }
    }

    public string[] GetAnimationList()
        => _masterAnimator?.GetAnimationList() ?? _activeAnimators.SelectMany(a => a.GetAnimationList()).Distinct().ToArray();

    public bool IsAnimationLooping(StringName animName) => LeadFor(animName)?.IsAnimationLooping(animName) ?? false;
}
