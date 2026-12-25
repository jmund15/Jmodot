#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using System;
using System.Linq;
using Godot;
using Jmodot.Implementation.Shared;

/// <summary>The setup faults of one edited object, read again after every edit. It takes no room while there are none.</summary>
[Tool]
public partial class SetupBanner : PanelContainer
{
    private readonly GodotObject? _edited;
    private readonly Type? _type;
    private readonly Label? _text;
    private bool _refreshPending;

    public SetupBanner()
    {
    }

    public SetupBanner(GodotObject edited, Type type)
    {
        _edited = edited;
        _type = type;
        _text = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddChild(_text);
        Refresh();
    }

    public override void _EnterTree()
    {
        if (_text == null) { return; }

        var warning = GetThemeColor("warning_color", "Editor");
        _text.AddThemeColorOverride("font_color", warning);
        var box = new StyleBoxFlat { BgColor = warning with { A = 0.12f }, BorderColor = warning, BorderWidthLeft = 3 };
        box.SetContentMarginAll(6f);
        AddThemeStyleboxOverride("panel", box);
        EditSignals.Connect(this, MethodName.QueueRefresh);
    }

    public override void _ExitTree() => EditSignals.Disconnect(this, MethodName.QueueRefresh);

    /// <summary>Reads the faults once this edit has finished, however many signals it sent. Public because the engine calls it.</summary>
    public void QueueRefresh()
    {
        if (_refreshPending) { return; }
        _refreshPending = true;
        CallDeferred(MethodName.Refresh);
    }

    public void Refresh()
    {
        _refreshPending = false;
        if (_text == null || !IsInstanceValid(_edited)) { return; }

        var faults = _edited is Node node ? ConfigWarnings.SetupFaults(node, _type!) : ConfigWarnings.SetupFaults((Resource)_edited!);
        Visible = faults.Length > 0;
        _text.Text = string.Join("\n", faults.Select(fault => $"• {fault}"));
    }
}
#endif
