#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using System;
using Godot;
using Jmodot.Tools.DocTooltips.Editor;

/// <summary>
/// Installs all of Jmodot's editor help onto a host <see cref="EditorPlugin"/>: the <c>///</c> summaries as
/// tooltips and Create-dialog descriptions (<see cref="DocTooltipInstallation"/>), setup faults on the Resource
/// that has them, a list of the known blackboard keys, checks that name themselves in their row, a
/// number box in place of a hand-made number Resource, and warnings that follow an edit.
/// </summary>
/// <remarks>
/// It reads the host's own assembly and Jmodot's, so the game's key classes and scripts are found without
/// Jmodot naming them. Everything here follows the two rules on
/// <see cref="DocTooltipInstallation"/>: the engine holds only callables bound
/// by object id, never a delegate, and <see cref="Uninstall"/> frees at once.
/// The host derives from <see cref="ReloadSafeEditorPlugin"/> and calls <see cref="Install"/> and
/// <see cref="Uninstall"/> from the methods of the same names.
/// </remarks>
public sealed class EditorHelpInstallation
{
    private readonly EditorPlugin _host;
    private readonly EditorInspectorPlugin[] _inspectorPlugins;
    private readonly SelectionRecheck _recheck = new();
    private readonly RowNames _rowNames;
    private DocTooltipInstallation? _tooltips;

    private EditorHelpInstallation(EditorPlugin host)
    {
        _host = host;
        var types = new ScriptTypes(new[] { host.GetType().Assembly, typeof(EditorHelpInstallation).Assembly });
        _inspectorPlugins = new EditorInspectorPlugin[]
        {
            new SetupBannerInspectorPlugin(types),
            new BBKeyInspectorPlugin(types),
            new NumberRowInspectorPlugin(),
        };
        _rowNames = new RowNames(host.GetTree());
    }

    public static EditorHelpInstallation Install(EditorPlugin host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var installation = new EditorHelpInstallation(host);
        installation._tooltips = DocTooltipInstallation.Install(host);
        foreach (var plugin in installation._inspectorPlugins) { host.AddInspectorPlugin(plugin); }
        installation._recheck.Attach();
        installation._rowNames.Attach();
        return installation;
    }

    public void Uninstall()
    {
        foreach (var plugin in _inspectorPlugins) { _host.RemoveInspectorPlugin(plugin); }
        _recheck.Detach();
        _recheck.Free();
        _rowNames.Detach();
        _rowNames.Free();
        _tooltips?.Uninstall();
        _tooltips = null;
    }
}
#endif
