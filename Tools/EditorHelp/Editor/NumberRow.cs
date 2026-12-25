#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;
using Attribute = Jmodot.Core.Stats.Attribute;

/// <summary>The Inspector row of a slot that holds a number: a number box and an optional stat.</summary>
[Tool]
public partial class NumberRow : EditorProperty
{
    private readonly NumberRowInspectorPlugin? _plugin;
    private readonly bool _wholeNumber;
    private readonly NumberField? _field;
    private readonly Button? _asResource;

    public NumberRow()
    {
    }

    public NumberRow(NumberRowInspectorPlugin plugin, bool wholeNumber)
    {
        _plugin = plugin;
        _wholeNumber = wholeNumber;

        _field = new NumberField(wholeNumber);
        _field.Connect(NumberField.SignalName.NumberEdited, new Callable(this, MethodName.OnNumber));
        _field.Connect(NumberField.SignalName.StatEdited, new Callable(this, MethodName.OnStat));
        _asResource = new Button { Text = "Edit as a resource", ClipText = true };
        _asResource.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.OnAsResource));
        _field.More!.AddChild(_asResource);
        _field.More.Connect(CanvasItem.SignalName.VisibilityChanged, new Callable(this, MethodName.OnMoreToggled));

        AddChild(_field);
        AddChild(_field.More);
        foreach (var control in _field.Focusable) { AddFocusable(control); }
    }

    private Resource? Slot => GetEditedObject().Get(GetEditedProperty()).As<Resource>();

    public override void _UpdateProperty()
    {
        if (_field == null) { return; }

        var slot = Slot;
        if (!NumberSlot.CanShow(slot))
        {
            GetEditedObject().NotifyPropertyListChanged();
            return;
        }

        _field.Display(NumberSlot.TryRead(slot, out var content) ? content.Number : null, content.Stat);
    }

    public override void _SetReadOnly(bool readOnly)
    {
        if (_field == null) { return; }

        _field.SetReadOnly(readOnly);
        _asResource!.Disabled = readOnly;
    }

    /// <summary>Public, like the three methods below, because the engine calls it.</summary>
    public void OnNumber(double number)
    {
        NumberSlot.TryRead(Slot, out var content);
        Write(content with { Number = number });
    }

    public void OnStat(Resource? stat)
    {
        NumberSlot.TryRead(Slot, out var content);
        Write(content with { Stat = stat as Attribute });
    }

    /// <summary>Hands the slot to the ordinary Resource row, which offers the richer definitions, files and "Clear".</summary>
    public void OnAsResource() => _plugin?.ShowResourceRow(GetEditedObject(), GetEditedProperty());

    /// <summary>The engine draws a frame for the lower half of a row even while that half is hidden, so it is set only while shown.</summary>
    public void OnMoreToggled() => SetBottomEditor(_field!.More!.Visible ? _field.More : null);

    private void Write(NumberSlot.Content content)
        => EmitChanged(GetEditedProperty(), NumberSlot.Write(Slot, _wholeNumber, content));
}
#endif
