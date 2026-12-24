namespace Jmodot.Core.Actors;

using Jmodot.Core.Stats;
using Jmodot.Implementation.Actors;

/// <summary>
/// Dimension-neutral contract behind the shared <c>BBDataSig.ExternalForceReceiver</c> key.
/// The 2D and 3D receivers publish under one key so consumers address the concept rather than
/// the dimension; without this contract a consumer resolving that key by concrete type silently
/// gets nothing from the other dimension's receiver, and the sustained-force attribution and
/// control-loss paths degrade with no log.
/// </summary>
/// <remarks>
/// Deliberately excluded because they cannot be expressed dimension-neutrally over the current
/// provider interfaces: internal-provider registration (<see cref="Jmodot.Core.Environment.IForceProvider2D"/> and
/// <see cref="Jmodot.Core.Environment.IForceProvider3D"/> share no base type), the vector-valued force/offset queries, and the
/// velocity-offset capture split (<see cref="Jmodot.Core.Environment.IForceProvider2D"/> carries no <c>IsCaptureForce</c>
/// concept at all, so a 2D receiver reports zero capture force by construction). Consumers that
/// need those work against the concrete receiver.
/// </remarks>
public interface IExternalForceReceiver
{
    /// <summary>
    /// Magnitude of the aggregated capture-tagged force on <paramref name="target"/> — the
    /// control-loss quantity. Zero when the target is not of this receiver's dimension.
    /// </summary>
    float GetCaptureForceMagnitude(Node target);

    /// <summary>
    /// Magnitude of the aggregated force from every active provider, capture-tagged or not.
    /// Zero when the target is not of this receiver's dimension.
    /// </summary>
    float GetTotalForceMagnitude(Node target);

    /// <summary>
    /// The provider node contributing the strongest force to <paramref name="target"/>, or null
    /// when no provider is active. Used for sustained-force damage attribution.
    /// </summary>
    Node? GetDominantForceSourceNode(Node target);

    /// <summary>
    /// How strongly <paramref name="target"/> is held right now: every capture provider's pull over the body's
    /// resistance, the number <see cref="ControlPolicy"/>'s two thresholds are compared with.
    /// </summary>
    float GetHold(Node target, IStatProvider? stats) => GetCaptureForceMagnitude(target);

    /// <summary>The policy that says what a hold does to this body.</summary>
    ForceControlPolicy ControlPolicy => ForceControlPolicy.Default;

    /// <summary>Whether something is carrying the body along, or was a moment ago.</summary>
    bool IsCarried => false;
}
