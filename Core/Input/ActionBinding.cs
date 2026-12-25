namespace Jmodot.Core.Input;

using Jmodot.Core.Shared;
using Jmodot.Core.Shared.Attributes;

/// <summary>Defines the link between an abstract action and a Godot InputMap string.</summary>
[GlobalClass, Tool]
public partial class ActionBinding : Resource, IResourceConfigurationWarnings
{
    /// <summary>The game action this button performs.</summary>
    [Export, RequiredExport] public InputAction Action { get; set; } = null!;

    /// <summary>
    ///     The name of the action as defined in Godot's InputMap. A StringName because input is polled by it every
    ///     frame: a string is converted on each call, and every conversion is an object the collector must finalize.
    /// </summary>
    [Export]
    public StringName GodotActionName { get; set; } = "";

    /// <summary>When the action fires: on the press, on the release, or for as long as the button is held.</summary>
    [Export] public InputActionPollType PollType { get; set; } = InputActionPollType.JustPressed;

    public string[] GetResourceConfigurationWarnings()
    {
        if (GodotActionName == null || GodotActionName.IsEmpty)
        {
            return new[] { "Godot Action Name is empty, so this binding is never pressed." };
        }
        var fault = InputNameCheck.FindFault("Godot Action Name", GodotActionName);
        return fault == null ? System.Array.Empty<string>() : new[] { fault };
    }
}
