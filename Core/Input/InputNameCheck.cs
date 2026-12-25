namespace Jmodot.Core.Input;

/// <summary>Checks a typed Input Map action name against the project's Input Map.</summary>
internal static class InputNameCheck
{
    /// <summary>The fault in <paramref name="name"/> as written in the field <paramref name="label"/>, or null.</summary>
    public static string? FindFault(string label, StringName name)
    {
        if (ProjectSettings.HasSetting($"input/{name}")) { return null; }
        return $"{label} '{name}' is not an action in the project's Input Map, so it is never pressed.";
    }
}
