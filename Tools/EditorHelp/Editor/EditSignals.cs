#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;

/// <summary>
/// The two signals the editor sends after any edit, an undo or a redo. A listener is bound by object id
/// and method name, so the engine skips one that is gone instead of calling into freed code.
/// </summary>
internal static class EditSignals
{
    internal static void Connect(GodotObject listener, StringName method)
    {
        var history = EditorInterface.Singleton.GetEditorUndoRedo();
        var callable = new Callable(listener, method);
        foreach (var signal in Signals())
        {
            if (!history.IsConnected(signal, callable)) { history.Connect(signal, callable); }
        }
    }

    internal static void Disconnect(GodotObject listener, StringName method)
    {
        var history = EditorInterface.Singleton.GetEditorUndoRedo();
        var callable = new Callable(listener, method);
        foreach (var signal in Signals())
        {
            if (history.IsConnected(signal, callable)) { history.Disconnect(signal, callable); }
        }
    }

    private static StringName[] Signals()
        => new[] { EditorUndoRedoManager.SignalName.HistoryChanged, EditorUndoRedoManager.SignalName.VersionChanged };
}
#endif
