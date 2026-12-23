namespace Jmodot.Core.Interaction;

/// <summary>
/// Interface for world objects that respond to an in-place interaction (the configured
/// interact action) without being picked up or moved. Detected and dispatched by
/// <see cref="Jmodot.Implementation.Interaction.InteractorComponent3D"/>, which filters candidates via <see cref="CanInteract"/>
/// and invokes <see cref="Interact"/> on the nearest eligible target.
///
/// <para>Implementers MUST be <see cref="Node3D"/> — the dispatcher detects them via Area
/// signals and reads their <c>GlobalPosition</c> for nearest-target selection.</para>
/// </summary>
public interface IInteractable3D
{
    /// <summary>
    /// Whether this object can currently be interacted with by the given interactor.
    /// Used by the dispatcher to filter candidates before selection.
    /// </summary>
    bool CanInteract(Node3D interactor);

    /// <summary>
    /// Whether a press by <paramref name="interactor"/> would do nothing right now. Unlike an ineligible target
    /// (<see cref="CanInteract"/>), one that refuses can still be targeted, so its feedback can say why; it only gives way:
    /// the dispatcher prefers any target that would act, and leaves the press to whatever else listens for it. Answer
    /// with the same test <see cref="Interact"/> makes.
    /// </summary>
    bool RefusesPress(Node3D interactor) => false;

    /// <summary>
    /// Execute the interaction. Called when the interact action is pressed while this
    /// interactable is the nearest in-range target that passes <see cref="CanInteract"/>.
    /// The interactor is the entity node (e.g., the player), resolved from the Blackboard.
    /// </summary>
    void Interact(Node3D interactor);
}
