namespace Jmodot.Implementation.Visual.Sprite;

using Jmodot.Implementation.Shared;
using System;
using System.Collections.Generic;
using Godot;
using Jmodot.Core.AI.BB;
using Jmodot.Core.Components;
using Jmodot.Core.Interaction;
using Jmodot.Core.Visual.Animation.Sprite;
using Jmodot.Core.Visual.Sprite;
using Jmodot.Implementation.AI.BB;
using Jmodot.Implementation.Interaction.Attachment;
using Jmodot.Implementation.Visual.Animation.Sprite;
using Shared;
using GCol = Godot.Collections;

/// <summary>
/// Fits a rider's attach art to whatever host it is riding, for the whole ride and no longer: mirrored to the host's
/// facing, and drawn over the host's body. Authored under the RIDER's visuals: the art being mirrored is the rider's, and the host needs
/// no knowledge that anything is watching it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Facing is read from clip RESOLUTION, not from a flip flag.</b> No host exposes a facing scalar —
/// a directional-clip host carries facing in which variant it selected, and
/// <see cref="FacingFlipController"/>'s own flip state is per-composer-slot. So this derives from the
/// <see cref="DirectionalAnimRequest.Direction"/> the host last resolved against, which every host
/// topology reports through <see cref="IDirectionalResolutionSource"/> — directional-clip hosts and
/// FlipH hosts alike.
/// </para>
/// <para>
/// <b>Event observation alone is stale by default</b>, which is why the attach path also reads
/// <see cref="IDirectionalResolutionSource.TryGetLastResolution"/>: a host standing still emits no
/// resolution, so roughly half of all attaches would render un-mirrored until the host next moved.
/// </para>
/// <para>Required BB key: <see cref="BBDataSig.AttachmentRider"/> — with no rider there is no ride to
/// mirror, so its absence fails initialization rather than leaving a silent node in the scene.</para>
/// </remarks>
[GlobalClass, Tool]
public partial class HostFacingMirror3D : Node, IComponent
{
    /// <summary>
    /// The rider's attach-art sprites to mirror. An explicit list, never a subtree walk: the rider's
    /// visuals also hold its locomotion art, which has its own facing rules.
    /// </summary>
    // A field, not a property: node-reference exports on properties deserialize empty when a scene is
    // instantiated at runtime, and every rider that uses this is a spawned entity.
    [Export] public GCol.Array<Node> Sprites = new();

    /// <summary>
    /// The rider's facing profile. This node reads ONLY its mirror channel, and leaving it empty is a
    /// working configuration: the attach art then mirrors as right-facing art, which is what every mount
    /// authored before profiles existed already did.
    /// </summary>
    [Export] public FacingProfile3D? FacingProfile { get; set; }

    private bool EffectiveArtFacesRight => this.FacingProfile?.Mirror?.ArtFacesRight ?? MirrorFacingConfig.DefaultArtFacesRight;

    private readonly SpriteTargetSet3D _targets = new();
    private AttachmentRiderComponent3D? _rider;
    private IDirectionalResolutionSource? _hostSource;
    private bool _warnedNoHostSource;
    private readonly List<float> _authoredSortingOffsets = new();

    public override void _Ready() => this.SetProcess(false);

    // Read every frame of the ride: the host's sprite box changes with each clip, squash and growth.
    public override void _Process(double delta)
    {
        if (this._rider is not { IsAttached: true, Host: { } host }) { return; }

        for (var i = 0; i < this._targets.Resolved.Count; i++)
        {
            var sprite = this._targets.Resolved[i];
            if (!GodotObject.IsInstanceValid(sprite)) { continue; }

            // Measured with the authored offset, never with the one written here last frame.
            sprite.SortingOffset = this._authoredSortingOffsets[i] + host.SortingLeadFor(sprite);
        }
    }

    private void RestoreSorting()
    {
        this.SetProcess(false);
        for (var i = 0; i < this._targets.Resolved.Count; i++)
        {
            if (GodotObject.IsInstanceValid(this._targets.Resolved[i])) { this._targets.Resolved[i].SortingOffset = this._authoredSortingOffsets[i]; }
        }
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>(ConfigWarnings.SetupFaults(this));

        if (this.Sprites.Count == 0)
        {
            warnings.Add("Sprites is empty, so this node mirrors nothing. Assign the rider's attach-art sprites.");
        }

        warnings.AddRange(SpriteTargetSet3D.DescribeExplicitListProblems(this.Sprites));

        if (this.FacingProfile != null && this.FacingProfile.Mirror == null)
        {
            warnings.Add("The assigned FacingProfile3D carries no MirrorFacingConfig. This node reads only "
                + "the mirror channel, so the profile does nothing here. Add a Mirror channel, or clear the "
                + "profile to keep the default right-facing behavior.");
        }

        if (this.FacingProfile?.ValidateConfiguration() is { } profileProblem)
        {
            warnings.Add(profileProblem);
        }

        if (this.GetParent() != null && !this.HasRiderInEntity())
        {
            warnings.Add("No AttachmentRiderComponent3D on this entity. Host-facing mirroring only means "
                + "anything for a rider, so this node would never do anything here.");
        }

        return warnings.ToArray();
    }

    /// <remarks>
    /// Scoped by <c>Owner</c> — the entity scene's root for anything authored in it — rather than by a
    /// fixed number of hops up: the rider component lives wherever that entity groups its combat
    /// components, which is a subtree away from the visuals this node sits in.
    /// </remarks>
    private bool HasRiderInEntity()
    {
        var entity = this.Owner ?? this.GetParent();
        return entity != null && entity.TryGetFirstChildOfType<AttachmentRiderComponent3D>(out _, true);
    }

    #region IComponent

    public bool IsInitialized { get; private set; }
    public event Action Initialized = delegate { };

    /// <summary>
    /// An empty or holey sprite list is an authoring mistake, not a missing capability, so it earns an
    /// Error of its own here on top of the configuration warning — the two rungs cover the designer who
    /// never opens the scene dock and the one who never reads the log.
    /// </summary>
    public bool Initialize(IBlackboard bb)
    {
        this.FollowHost(null);

        if (!this.ValidateSprites()) { return false; }
        if (this._authoredSortingOffsets.Count == 0)
        {
            foreach (var sprite in this._targets.Resolved) { this._authoredSortingOffsets.Add(sprite.SortingOffset); }
        }

        if (!bb.TryGet<AttachmentRiderComponent3D>(BBDataSig.AttachmentRider, out var rider) || rider == null)
        {
            JmoLogger.Debug(this, "[Attachment] No AttachmentRiderComponent3D on the blackboard — nothing to mirror.");
            return false;
        }

        this._rider = rider;
        IsInitialized = true;
        Initialized();
        return true;
    }

    private bool ValidateSprites()
    {
        if (this._targets.TryResolveExplicit(this.Sprites, out var error)) { return true; }

        JmoLogger.Error(this, $"[Attachment] HostFacingMirror3D cannot mirror the rider's attach art — {error} "
            + "Fix every entry — one bad slot means one pose silently stops mirroring.");
        return false;
    }

    /// <summary>
    /// Phase 2, and with catch-up: the rider is a sibling component, so its events are only safe here —
    /// and an entity re-initialized while already riding (pool reuse, scene rebind) would otherwise wait
    /// for a second attach that never comes.
    /// </summary>
    public void OnPostInitialize()
    {
        if (this._rider == null) { return; }

        this.BindWhileInTree<AttachmentRiderComponent3D, Action<IAttachmentHost>>(this._rider, this.OnAttachmentStarted,
            static (r, h) => r.AttachmentStarted += h, static (r, h) => r.AttachmentStarted -= h);
        this.BindWhileInTree<AttachmentRiderComponent3D, Action<DetachCause>>(this._rider, this.OnAttachmentEnded,
            static (r, h) => r.AttachmentEnded += h, static (r, h) => r.AttachmentEnded -= h);

        if (this._rider is { IsAttached: true, Host: not null })
        {
            this.OnAttachmentStarted(this._rider.Host);
        }
    }

    public Node GetUnderlyingNode() => this;

    #endregion

    // The ride can start, change host or end while this node is out of the tree and hears nothing.
    public override void _EnterTree()
    {
        if (!IsInitialized || this._rider == null) { return; }

        if (this._rider is { IsAttached: true, Host: not null })
        {
            this.OnAttachmentStarted(this._rider.Host);
            return;
        }

        this.RestoreSorting();
        if (this._hostSource == null) { return; }

        this.FollowHost(null);
        this.ApplyFlip(false);
    }

    private void OnAttachmentStarted(IAttachmentHost host)
    {
        this.SetProcess(true);
        this.FollowHost(ResolveHostSource(host.HostEntity));
        if (this._hostSource == null)
        {
            this.WarnNoHostSourceOnce(host);
            return;
        }

        if (this._hostSource.TryGetLastResolution(out var request)) { this.ApplyMirror(request); }
    }

    private void OnAttachmentEnded(DetachCause cause)
    {
        this.RestoreSorting();
        this.FollowHost(null);
        this.ApplyFlip(false);
    }

    /// <summary>
    /// Deterministic by construction, mirroring <see cref="FacingFlipController"/>'s own resolution: a
    /// composed host carries TWO resolution sources, so first-child-of-interface would answer whichever
    /// the scene happened to list first. The composer's composite animator is the one that actually
    /// resolves the host's art; a <c>DirectionSet</c>-less orchestrator is skipped because it reports a
    /// zero facing forever, which reads as pure-vertical and would silently never mirror.
    /// </summary>
    private static IDirectionalResolutionSource? ResolveHostSource(Node3D hostEntity)
    {
        if (hostEntity.TryGetFirstChildOfType<VisualComposer>(out var composer, true)
            && composer?.CompositeAnimator != null)
        {
            return composer.CompositeAnimator;
        }

        foreach (var source in hostEntity.GetChildrenOfInterface<IDirectionalResolutionSource>(true))
        {
            if (source is AnimationOrchestrator { DirectionSet: null }) { continue; }
            // An overlay keeps itself off the blackboard and turns only while it plays, so it cannot answer for the body.
            if (source is AnimationOrchestrator { PublishToBlackboard: false }) { continue; }

            return source;
        }

        return null;
    }

    /// <remarks>
    /// The animator and resolved clip name are deliberately unread: the rider's attach art is
    /// single-direction by construction, so unlike <see cref="FacingFlipController"/> there is no
    /// already-facing-correct case to clear, and every resolution the host fans out carries the same
    /// facing.
    /// </remarks>
    private void OnResolutionApplied(IAnimComponent animator, StringName? resolvedName, DirectionalAnimRequest request)
    {
        this.ApplyMirror(request);
    }

    private void ApplyMirror(DirectionalAnimRequest request)
    {
        // Shared mirror convention (single source in JmoMath): null == pure-vertical → hold current, so a
        // host walking straight up-screen keeps the last horizontal facing rather than snapping.
        var mirror = JmoMath.ShouldMirrorHorizontal(request.Direction.X, this.EffectiveArtFacesRight);
        if (mirror == null) { return; }

        this.ApplyFlip(mirror.Value);
    }

    private void ApplyFlip(bool flip)
    {
        if (this._rider != null) { this._rider.IsArtMirrored = flip; }

        foreach (var sprite in this._targets.Resolved)
        {
            if (!GodotObject.IsInstanceValid(sprite)) { continue; }

            sprite.FlipH = flip;
        }
    }

    private void FollowHost(IDirectionalResolutionSource? source)
    {
        this._hostSource = source;
        this.RebindWhileInTree<IDirectionalResolutionSource, Action<IAnimComponent, StringName?, DirectionalAnimRequest>>(
            source, this.OnResolutionApplied,
            static (s, h) => s.DirectionalResolutionApplied += h, static (s, h) => s.DirectionalResolutionApplied -= h);
    }

    private void WarnNoHostSourceOnce(IAttachmentHost host)
    {
        if (this._warnedNoHostSource) { return; }
        this._warnedNoHostSource = true;

        JmoLogger.Warning(this, $"[Attachment] Host '{host.HostEntity.Name}' announces no usable clip "
            + "resolution, so this rider's attach art cannot follow its facing. Give the host a "
            + "VisualComposer, or an AnimationOrchestrator with a DirectionSet3D.");
    }
}
