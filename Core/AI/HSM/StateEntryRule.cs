namespace Jmodot.Core.AI.HSM;

using System.Collections.Generic;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;

/// <summary>
/// When a state takes over from its siblings. It sits on the state that is entered and names no node, so any scene
/// can share it.
/// </summary>
[GlobalClass, Tool]
public partial class StateEntryRule : MoveRule, IResourceConfigurationWarnings
{
    /// <summary>
    /// How hard this rule pushes. It takes over when it beats the running state's Guard. Normal: Open states.
    /// Strong: also Steady. Unstoppable: also Locked. A Final state is never taken over.
    /// </summary>
    [Export] public EntryStrength Strength { get; private set; } = EntryStrength.Normal;

    /// <summary>Take over even when the running state asks to finish first (its minimum time or its clip). On by default.</summary>
    [Export] public override bool Urgent { get; protected set; } = true;

    /// <summary>May also restart the state that owns this rule, whatever that state's own Guard. Off by default.</summary>
    [Export] public bool Restarts { get; private set; }

    /// <summary>Whether this rule takes over a state held by <paramref name="guard"/>.</summary>
    public bool Beats(StateGuard guard) => (int)Strength > (int)guard;

    public string[] GetResourceConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (Conditions.Count == 0)
        {
            warnings.Add("has no Conditions, so it never takes over. Add the check that should start this state.");
        }
        warnings.AddRange(ConfigWarnings.ResourceSlotWarnings("Conditions", Conditions));
        return warnings.ToArray();
    }

    #region Test Helpers
#if TOOLS
    internal void SetStrength(EntryStrength strength) => Strength = strength;
    internal void SetRestarts(bool restarts) => Restarts = restarts;
#endif
    #endregion
}
