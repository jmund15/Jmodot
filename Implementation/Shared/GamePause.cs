namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using Core.Shared;
using Godot;

/// <summary>
/// Pauses the scene tree while any node holds it. Host one in the always-present tree and pause through it, never by
/// writing <see cref="SceneTree.Paused"/>: a hold ends by itself when its owner leaves play.
/// </summary>
[GlobalClass]
public partial class GamePause : Node, ISceneSingleton<GamePause>
{
    private static readonly SceneSingletonSlot<GamePause> Slot = new();

    private readonly NodeClaims<bool> _holds;
    private SceneTree? _tree;
    private bool _paused;

    public GamePause()
    {
        _holds = new NodeClaims<bool>(this);
        _holds.Changed += Apply;
    }

    public static GamePause? Instance => Slot.Instance;

    public static string AbsenceRemedy => "Add a GamePause node to the autoload scene.";

    public bool IsPaused => _holds.Count > 0;

    /// <summary>Who keeps the game paused, for a debug line.</summary>
    public IEnumerable<Node> Holders => _holds.Owners;

    /// <summary>Pauses the tree until <paramref name="owner"/> releases or leaves play. A second hold by one owner changes nothing.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is null.</exception>
    /// <exception cref="InvalidOperationException">This node or <paramref name="owner"/> is outside the tree.</exception>
    public void Hold(Node owner) => _holds.Hold(owner, true);

    /// <returns>False when <paramref name="owner"/> held no pause.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is null.</exception>
    public bool Release(Node owner) => _holds.Release(owner);

    public override void _EnterTree()
    {
        if (!Slot.Claim(this)) { return; }
        _tree = GetTree();
    }

    public override void _ExitTree() => Slot.Release(this);

    // A freed pause node can report no more releases, so the tree must not stay paused behind it.
    public override void _Notification(int what)
    {
        if (what != NotificationPredelete || !_paused || _tree == null) { return; }
        _tree.Paused = false;
    }

    // A tree this node did not pause is never unpaused by it.
    private void Apply()
    {
        bool paused = IsPaused;
        if (_tree != null && (paused || _paused)) { _tree.Paused = paused; }
        _paused = paused;
    }

    #region Test Helpers
#if TOOLS
    internal static void SetInstanceForTesting(GamePause? pause)
    {
        Slot.Reset();
        if (pause != null) { Slot.Claim(pause); }
    }
#endif
    #endregion
}
