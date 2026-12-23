namespace Jmodot.Implementation.Visual.WorldUi;

using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.Shared.Attributes;
using Jmodot.Implementation.Shared;

/// <summary>
/// A trigger for a <see cref="WorldUiPrompt"/>: the prompt shows while any body is inside this area's shape. Add it
/// under the host, give it a <c>CollisionShape3D</c> and the <c>collision_mask</c> of the bodies that should open it,
/// and point <see cref="Prompt"/> at the prompt. It owns one gate, <see cref="GateName"/>, which it closes at ready.
/// It only detects, so it sits on no collision layer, is not monitorable, and the Inspector offers neither field.
/// </summary>
[GlobalClass, Tool]
public partial class WorldUiProximityGate : Area3D
{
    private readonly HashSet<Node3D> _inside = new();

    private WorldUiPrompt _prompt = null!;
    private StringName _gateName = "proximity";

    /// <summary>The prompt this gate opens and closes. Required: with none, the gate throws at ready.</summary>
    [Export, RequiredExport]
    public WorldUiPrompt Prompt
    {
        get => _prompt;
        set
        {
            _prompt = value;
            UpdateConfigurationWarnings();
        }
    }

    /// <summary>
    /// The gate name this trigger owns on the prompt. The prompt shows while every named gate is open, so two triggers
    /// with different names show it only when both hold a body. For either area to show it, put both shapes under one trigger.
    /// </summary>
    [Export]
    public StringName GateName
    {
        get => _gateName;
        set
        {
            _gateName = value;
            UpdateConfigurationWarnings();
        }
    }

    public WorldUiProximityGate()
    {
        CollisionLayer = 0;
        Monitorable = false;
    }

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { return; }

        this.ValidateRequiredExports();
        BodyEntered += OnBodyEntered;
        BodyExited += OnBodyExited;
        Prompt.SetGate(GateName, false);
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>();
        if (Prompt == null)
        {
            warnings.Add("Prompt is unset, so this gate has nothing to open and throws at ready. Point it at the host's WorldUiPrompt.");
        }

        warnings.AddRange(GatesSharingTheName().Select(other =>
            $"'{other.Name}' drives the same Prompt under the Gate Name '{GateName}', so a body leaving one area closes " +
            "the prompt for a body still in the other. For either area to open the prompt, put both shapes under one gate; " +
            "give the gates different names only when a body must be in both areas at once."));

        if (!this.GetChildren().OfType<CollisionShape3D>().Any())
        {
            warnings.Add("This gate has no CollisionShape3D child, so nothing can enter it and its prompt never shows.");
        }

        return warnings.ToArray();
    }

    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        StringName name = property["name"].AsStringName();
        if (name == Area3D.PropertyName.CollisionLayer || name == Area3D.PropertyName.Monitorable)
        {
            property["usage"] = (int)PropertyUsageFlags.None;
        }
    }

    /// <summary>The other gates under the prompt's host that write this gate's name on this prompt.</summary>
    private IEnumerable<WorldUiProximityGate> GatesSharingTheName()
        => Prompt?.GetParent() is { } host
            ? host.GetChildrenOfType<WorldUiProximityGate>().Where(other => other != this && other.Prompt == Prompt && other.GateName == GateName)
            : Enumerable.Empty<WorldUiProximityGate>();

    private void OnBodyEntered(Node3D body)
    {
        _inside.Add(body);
        Prompt.SetGate(GateName, true);
    }

    private void OnBodyExited(Node3D body)
    {
        _inside.Remove(body);
        Prompt.SetGate(GateName, _inside.Count > 0);
    }
}
