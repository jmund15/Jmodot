namespace Jmodot.Core.Dispositions;

using System.Collections.Generic;
using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
///     The scopes now entered, and the one in force. A scope enters before its descendants ready and exits
///     when it leaves the tree. A reader takes it from here, which also serves a node spawned outside the
///     scope's subtree.
/// </summary>
/// <remarks>
///     Scopes nest: the newest one still standing is in force, and when it leaves, the one entered before it
///     applies again. A scope that is a node counts only while it is in the tree and nothing is tearing it down.
/// </remarks>
public static class DispositionScope
{
    private static readonly List<IDispositionScope> Entered = new();

    /// <summary>The scope in force, or null when none stands.</summary>
    public static IDispositionScope? Active
    {
        get
        {
            for (int i = Entered.Count - 1; i >= 0; i--)
            {
                if (Entered[i] is not Node node || node.IsLiveInTree()) { return Entered[i]; }
            }

            return null;
        }
    }

    /// <summary>Puts <paramref name="scope" /> in force, over every scope entered before it.</summary>
    public static void Enter(IDispositionScope scope)
    {
        // A node freed without leaving would otherwise be held for good.
        Entered.RemoveAll(entered => ReferenceEquals(entered, scope)
                                     || (entered is GodotObject held && !GodotObject.IsInstanceValid(held)));
        Entered.Add(scope);
    }

    /// <summary>Takes <paramref name="scope" /> out, wherever it stands. A scope that is not entered is ignored.</summary>
    public static void Exit(IDispositionScope scope) => Entered.RemoveAll(entered => ReferenceEquals(entered, scope));
}
