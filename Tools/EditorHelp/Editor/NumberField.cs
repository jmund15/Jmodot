#if TOOLS
namespace Jmodot.Tools.EditorHelp.Editor;

using Godot;
using Attribute = Jmodot.Core.Stats.Attribute;

/// <summary>
/// A number box and an optional stat. It holds no Resource, so any row that edits the pair can use it. The
/// row places <see cref="More"/> itself, where a stat's name has room.
/// </summary>
[Tool]
public partial class NumberField : HBoxContainer
{
    [Signal] public delegate void NumberEditedEventHandler(double number);
    [Signal] public delegate void StatEditedEventHandler(Resource stat);

    private readonly EditorSpinSlider? _number;
    private readonly Button? _start;
    private readonly Button? _showMore;
    private readonly EditorResourcePicker? _stat;
    private readonly Label? _fallbackNote;

    public NumberField()
    {
    }

    public NumberField(bool wholeNumber)
    {
        _number = new EditorSpinSlider
        {
            Step = wholeNumber ? 1.0 : 0.001,
            EditingInteger = wholeNumber,
            ControlState = EditorSpinSlider.ControlStateEnum.Hide,
            AllowGreater = true,
            AllowLesser = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _number.Connect(Range.SignalName.ValueChanged, new Callable(this, MethodName.OnNumber));
        _start = new Button { Text = "Set a number", ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _start.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.OnStart));
        _showMore = new Button { Text = "…", ToggleMode = true };
        _showMore.Connect(BaseButton.SignalName.Pressed, new Callable(this, MethodName.OnShowMore));
        AddChild(_number);
        AddChild(_start);
        AddChild(_showMore);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;

        _stat = new EditorResourcePicker { BaseType = nameof(Attribute), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _stat.Connect(EditorResourcePicker.SignalName.ResourceChanged, new Callable(this, MethodName.OnStat));
        var statLine = new HBoxContainer();
        statLine.AddChild(new Label { Text = "From stat" });
        statLine.AddChild(_stat);
        _fallbackNote = new Label
        {
            Text = "The number applies when the stat is missing.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(1f, 1f, 1f, 0.6f),
        };
        More = new VBoxContainer { Visible = false };
        More.AddChild(statLine);
        More.AddChild(_fallbackNote);
    }

    internal Control[] Focusable => _number == null ? System.Array.Empty<Control>() : new Control[] { _number, _start! };

    /// <summary>The stat, shown while one is picked or the "…" button is down. The row can add its own choices.</summary>
    internal VBoxContainer? More { get; }

    /// <summary>Shows a pair without reporting it as an edit. No number shows a button that starts one.</summary>
    internal void Display(double? number, Attribute? stat)
    {
        if (_number == null) { return; }

        _number.Visible = number != null;
        _start!.Visible = number == null;
        _number.SetValueNoSignal(number ?? 0);
        _number.Suffix = stat?.Unit ?? string.Empty;
        _number.QueueRedraw();
        if (_stat!.EditedResource != stat) { _stat.EditedResource = stat; }
        _fallbackNote!.Visible = stat != null;
        if (stat != null) { _showMore!.SetPressedNoSignal(true); }
        OnShowMore();
    }

    internal void SetReadOnly(bool readOnly)
    {
        if (_number == null) { return; }

        _number.ReadOnly = readOnly;
        _start!.Disabled = readOnly;
        _stat!.Editable = !readOnly;
    }

    /// <summary>Public, like the three methods below, because the engine calls it.</summary>
    public void OnNumber(double number) => EmitSignal(SignalName.NumberEdited, number);

    public void OnStart() => OnNumber(0);

    public void OnStat(Resource? stat) => EmitSignal(SignalName.StatEdited, stat!);

    public void OnShowMore() => More!.Visible = _showMore!.ButtonPressed;
}
#endif
