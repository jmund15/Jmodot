#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;

/// <summary>
/// Asks the selected nodes for their warnings again after every edit. The Scene dock otherwise keeps the
/// triangle it had, because a change inside a Resource never tells the node that holds it.
/// </summary>
[Tool]
public partial class SelectionRecheck : GodotObject
{
    private bool _pending;

    internal void Attach() => EditSignals.Connect(this, MethodName.Queue);

    internal void Detach() => EditSignals.Disconnect(this, MethodName.Queue);

    /// <summary>Waits for the edit to finish. Public because the engine calls it.</summary>
    public void Queue()
    {
        if (_pending) { return; }
        _pending = true;
        CallDeferred(MethodName.Recheck);
    }

    public void Recheck()
    {
        _pending = false;
        foreach (var node in EditorInterface.Singleton.GetSelection().GetSelectedNodes()) { node.UpdateConfigurationWarnings(); }
    }
}
#endif
