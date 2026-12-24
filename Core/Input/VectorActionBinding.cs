namespace Jmodot.Core.Input;

using System.Linq;
using Jmodot.Core.Shared;
using Jmodot.Core.Shared.Attributes;
using Input = Godot.Input;

[GlobalClass, Tool]
public partial class VectorActionBinding : VectorBindingBase, IResourceConfigurationWarnings
{
    [ExportGroup("Godot InputMap Actions")]
    [Export, RequiredExport] public StringName Left { get; set; } = null!;
    [Export, RequiredExport] public StringName Right { get; set; } = null!;
    [Export, RequiredExport] public StringName Up { get; set; } = null!;
    [Export, RequiredExport] public StringName Down { get; set; } = null!;
    public override Vector2 GetVectorInput(Node3D entity)
    {
        return Input.GetVector(Left, Right, Up, Down);
    }

    public override VectorInputSemantic Semantic => VectorInputSemantic.Directional;

    public string[] GetResourceConfigurationWarnings()
        => new[] { ("Left", Left), ("Right", Right), ("Up", Up), ("Down", Down) }
            .Where(slot => slot.Item2 != null && !slot.Item2.IsEmpty)
            .Select(slot => InputNameCheck.FindFault(slot.Item1, slot.Item2))
            .OfType<string>()
            .ToArray();
}
