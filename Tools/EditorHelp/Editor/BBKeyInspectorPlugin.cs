#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.AI.BB;

/// <summary>Gives each <see cref="BBKeyAttribute"/> export a list of the known keys, beside the text box that takes any other.</summary>
[Tool]
public partial class BBKeyInspectorPlugin : EditorInspectorPlugin
{
    private readonly ScriptTypes? _types;
    private readonly string _keys = string.Empty;
    private bool _building;

    public BBKeyInspectorPlugin()
    {
    }

    public BBKeyInspectorPlugin(ScriptTypes types)
    {
        _types = types;
        _keys = string.Join(",", BBKeyCatalog.KnownKeys(types.All));
    }

    public override bool _CanHandle(GodotObject @object) => _types?.FindFor(@object) != null;

    public override bool _ParseProperty(
        GodotObject @object, Variant.Type type, string name, PropertyHint hintType, string hintString,
        PropertyUsageFlags usageFlags, bool wide)
    {
        if (_building || _types?.FindFor(@object) is not { } edited || !BBKeyCatalog.PicksAKey(edited, name)) { return false; }

        // The engine asks every inspector plugin for the editor it builds here, this one included.
        _building = true;
        var row = EditorInspector.InstantiatePropertyEditor(
            @object, type, name, PropertyHint.EnumSuggestion, _keys, (uint)usageFlags, wide);
        _building = false;

        AddPropertyEditor(name, row);
        return true;
    }
}
#endif
