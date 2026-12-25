namespace Jmodot.Core.Visual.Animation.Sprite;

using System;
using Godot;

/// <summary>
/// Announces which concrete clip a <see cref="DirectionalAnimRequest"/> resolved to, per animator.
/// Both resolution paths run the same <see cref="Jmodot.Implementation.Visual.Animation.Sprite.DirectionalClipResolver"/> — the composite fans out
/// per-slave, a leaf orchestrator resolves once — so this contract lets a consumer observe the
/// outcome without knowing which topology produced it.
/// </summary>
/// <remarks>
/// Deliberately NOT folded into <see cref="IAnimationOrchestrator"/>: announcing resolution varies
/// on an axis orthogonal to driving named animations, and an orchestrator implementation may
/// legitimately not be a source.
/// </remarks>
public interface IDirectionalResolutionSource
{
    /// <summary>
    /// Fired once per animator per resolution, including late-registration catch-up.
    /// <c>resolvedName</c> is the clip the animator was told to play, or null when nothing
    /// resolved (the animator was stopped/hidden). Comparing it against
    /// <see cref="DirectionalAnimRequest.BaseName"/> distinguishes undirected base art
    /// (single-direction, facing-flippable) from directional art (already facing-correct).
    /// </summary>
    event Action<IAnimComponent, StringName?, DirectionalAnimRequest> DirectionalResolutionApplied;

    /// <summary>
    /// The resolution state a late subscriber would otherwise have to wait for. Event-only observation is
    /// stale by default: a standing-still entity emits no resolution, so anything deriving facing from
    /// <see cref="DirectionalAnimRequest.Direction"/> would render un-mirrored until the entity next
    /// moves. False when this source has nothing to report yet.
    /// </summary>
    bool TryGetLastResolution(out DirectionalAnimRequest request);

    /// <summary>
    /// Tells <paramref name="listener"/> what each animator resolves the standing request to, with the
    /// arguments <see cref="DirectionalResolutionApplied"/> carries, so a late subscriber that keys on the
    /// clip need not wait for the next resolution. Reports nothing before the first request.
    /// </summary>
    void ReplayResolutions(Action<IAnimComponent, StringName?, DirectionalAnimRequest> listener) { }
}
