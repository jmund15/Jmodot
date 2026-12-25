#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;

/// <summary>
/// Puts the setup faults at the top of a Resource's Inspector, and of a node's whose own script does not run
/// in the editor. Any other node shows them itself, on the triangle in the Scene dock.
/// </summary>
[Tool]
public partial class SetupBannerInspectorPlugin : EditorInspectorPlugin
{
    private readonly ScriptTypes? _types;

    public SetupBannerInspectorPlugin()
    {
    }

    public SetupBannerInspectorPlugin(ScriptTypes types) => _types = types;

    public override bool _CanHandle(GodotObject @object)
        => _types?.FindFor(@object) != null && ScriptTypes.RunsInEditor(@object) == @object is Resource;

    public override void _ParseBegin(GodotObject @object)
    {
        if (_types?.FindFor(@object) is { } type) { AddCustomControl(new SetupBanner(@object, type)); }
    }
}
#endif
