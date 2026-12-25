#if TOOLS
namespace Jmodot.Tools;

using Godot;

/// <summary>
/// An editor plugin whose installation survives a C# rebuild under an open editor. The engine swaps the
/// assembly and calls neither <c>_EnterTree</c> nor <c>_ExitTree</c>, and what the plugin installed comes
/// back with its plain C# state empty. So this takes the installation down before the swap and puts it back
/// after.
/// </summary>
[Tool]
public abstract partial class ReloadSafeEditorPlugin : EditorPlugin, ISerializationListener
{
    /// <summary>Adds everything this plugin gives the editor. Runs again after each rebuild.</summary>
    protected abstract void Install();

    /// <summary>Removes everything <see cref="Install"/> added, freeing at once. Must be safe with nothing installed.</summary>
    protected abstract void Uninstall();

    public override void _EnterTree() => Install();

    public override void _ExitTree() => Uninstall();

    public void OnBeforeSerialize() => Uninstall();

    // Deferred because the other scripts are still being restored while this runs.
    public void OnAfterDeserialize() => CallDeferred(MethodName.Reinstall);

    /// <summary>Public because the engine calls it.</summary>
    public void Reinstall()
    {
        Install();
        // The engine rebuilt the Inspector while nothing was installed.
        EditorInterface.Singleton.GetInspector().GetEditedObject()?.NotifyPropertyListChanged();
    }
}
#endif
