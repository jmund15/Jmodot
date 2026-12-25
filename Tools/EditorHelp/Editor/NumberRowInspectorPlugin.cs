#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;

/// <summary>Gives every slot typed as a number definition a <see cref="NumberRow"/> while a number and a stat can describe it.</summary>
[Tool]
public partial class NumberRowInspectorPlugin : EditorInspectorPlugin
{
    private (ulong Owner, string Property)? _asResource;

    public override bool _CanHandle(GodotObject @object) => true;

    public override bool _ParseProperty(
        GodotObject @object, Variant.Type type, string name, PropertyHint hintType, string hintString,
        PropertyUsageFlags usageFlags, bool wide)
    {
        if (!NumberSlot.IsNumberSlot(type, hintType, hintString, out var wholeNumber)) { return false; }
        if (_asResource == (@object.GetInstanceId(), name))
        {
            _asResource = null;
            return false;
        }
        if (!NumberSlot.CanShow(@object.Get(name).As<Resource>())) { return false; }

        AddPropertyEditor(name, new NumberRow(this, wholeNumber));
        return true;
    }

    /// <summary>Rebuilds the Inspector with the ordinary Resource row for this one slot, until it is rebuilt again.</summary>
    internal void ShowResourceRow(GodotObject owner, string property)
    {
        _asResource = (owner.GetInstanceId(), property);
        owner.NotifyPropertyListChanged();
    }
}
#endif
