namespace Jmodot.Implementation.Shared;

using Core.Shared;
using Godot;

/// <summary>
/// Holds the one instance of an <see cref="ISceneSingleton{TSelf}"/>. A live incumbent keeps the slot, because
/// an evicted holder is told nothing and could not release what it built.
/// </summary>
/// <typeparam name="T">The singleton type.</typeparam>
public sealed class SceneSingletonSlot<T>
    where T : Node, ISceneSingleton<T>
{
    /// <summary>The holder, or null when nothing has claimed the slot.</summary>
    public T? Instance { get; private set; }

    /// <summary>
    /// Takes the slot for <paramref name="claimant"/> unless another node holds it and is live
    /// (<c>IsLiveInTree</c>); an incumbent that is freed, outside the tree or inside a scene being torn down is
    /// replaced. A refusal logs one Error, and a refused claimant that is inside the tree is disabled and freed. In the
    /// editor a refusal does neither.
    /// </summary>
    /// <returns>True when <paramref name="claimant"/> holds the slot.</returns>
    public bool Claim(T claimant)
    {
        if (Instance == claimant) { return true; }

        if (Instance.IsLiveInTree())
        {
            if (!Engine.IsEditorHint())
            {
                JmoLogger.Error(claimant, $"{typeof(T).Name} '{claimant.Name}' is refused the singleton slot: a live "
                    + $"'{Instance!.Name}' at {Instance.GetPath()} keeps it. A scene hosts exactly one. {T.AbsenceRemedy}");

                // One that is not in a scene yet is still its maker's to add or free.
                if (claimant.IsInsideTree())
                {
                    claimant.ProcessMode = Node.ProcessModeEnum.Disabled;
                    claimant.QueueFree();
                }
            }

            return false;
        }

        Instance = claimant;
        return true;
    }

    /// <summary>Empties the slot when <paramref name="claimant"/> holds it.</summary>
    /// <returns>True only for the holder.</returns>
    public bool Release(T claimant)
    {
        if (Instance != claimant) { return false; }

        Instance = null;
        return true;
    }

    /// <summary>Empties the slot whoever holds it.</summary>
    public void Reset() => Instance = null;
}
