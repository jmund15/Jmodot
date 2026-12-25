#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;
using Jmodot.Core.Shared;

/// <summary>
/// Shows the words of an <see cref="IRowText"/> Resource on its Inspector button, in place of its type name.
/// Only the button's text changes: nothing is written to the Resource or its file.
/// </summary>
/// <remarks>
/// The engine writes the button's text again whenever the row updates and tells nobody, but the button then
/// redraws, so each picker's button is watched for that. An edit deeper in the Resource changes the words
/// without a redraw, so every edit asks as well.
/// </remarks>
[Tool]
public partial class RowNames : GodotObject
{
    private static readonly StringName Watched = "jmodot_row_names";

    private readonly SceneTree? _tree;
    private bool _pending;

    public RowNames()
    {
    }

    public RowNames(SceneTree tree) => _tree = tree;

    internal void Attach()
    {
        _tree!.Connect(SceneTree.SignalName.NodeAdded, new Callable(this, MethodName.OnNodeAdded));
        EditSignals.Connect(this, MethodName.Queue);
    }

    internal void Detach()
    {
        _tree!.Disconnect(SceneTree.SignalName.NodeAdded, new Callable(this, MethodName.OnNodeAdded));
        EditSignals.Disconnect(this, MethodName.Queue);
    }

    /// <summary>Public, like the two methods below, because the engine calls it.</summary>
    public void OnNodeAdded(Node node)
    {
        if (node is not EditorResourcePicker picker || FindButton(picker) is not { } button) { return; }

        picker.AddToGroup(Watched);
        var redrawn = new Callable(this, MethodName.Queue);
        if (!button.IsConnected(CanvasItem.SignalName.Draw, redrawn)) { button.Connect(CanvasItem.SignalName.Draw, redrawn); }
        Queue();
    }

    public void Queue()
    {
        if (_pending || _tree == null) { return; }
        _pending = true;
        CallDeferred(MethodName.Paint);
    }

    public void Paint()
    {
        _pending = false;
        foreach (var node in _tree!.GetNodesInGroup(Watched))
        {
            if (node is not EditorResourcePicker { EditedResource: IRowText and Resource named } picker) { continue; }

            var words = named.RowLabel();
            if (FindButton(picker) is { } button && button.Text != words) { button.Text = words; }
        }
    }

    /// <summary>
    /// The button that names and opens the Resource. The picker's others (share, load, menu) are as wide as
    /// their icon; this one takes the room that is left.
    /// </summary>
    private static Button? FindButton(EditorResourcePicker picker)
    {
        foreach (var child in picker.GetChildren(includeInternal: true))
        {
            if (child is Button button && button.SizeFlagsHorizontal.HasFlag(Control.SizeFlags.Expand)) { return button; }
        }
        return null;
    }
}
#endif
