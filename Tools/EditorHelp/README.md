# Editor help

Editor help for whoever authors with Jmodot. One installation class, `EditorHelpInstallation`,
registers all of it on a host that derives from `ReloadSafeEditorPlugin`.

| What a designer sees | Where it comes from |
|---|---|
| A field's `/// <summary>` as its tooltip, and a class's as its description in the Create dialog | [`DocTooltips`](../DocTooltips/README.md), which needs `<GenerateDocumentationFile>` set in the `.csproj` |
| A banner at the top of a Resource's Inspector, listing what is set up wrong in it and below it | `ConfigWarnings.SetupFaults`, the same walk a node's dock warnings use |
| The same banner on a node whose script does not run in the editor, such as a creature's root | The same walk, with the type read off the script's path (`ScriptTypes`) |
| A list of known blackboard keys on a key export, which still takes a typed key | `[BBKey]` on the export, `[BBKeyClass]` on a class of keys |
| "Range 0 to 3 m" on a check's row instead of its type name | `IRowText`, implemented by the check. An author's own name for the Resource wins |
| A number box and an optional stat instead of a hand-made number Resource | `NumberSlot`, on any export typed `BaseFloatValueDefinition` or `BaseIntValueDefinition` |
| The Scene dock's warning triangle follows an edit inside a Resource | `SelectionRecheck` asks the selected nodes again |

## Setting it up in a project

Create `res://addons/jmodot_editor_help/plugin.cfg` with `script="EditorHelpPlugin.cs"`, put this beside
it, and enable the plugin in `project.godot`.

```csharp
#if TOOLS
[Tool]
public partial class EditorHelpPlugin : ReloadSafeEditorPlugin
{
    private EditorHelpInstallation? _installation;

    protected override void Install() => _installation = EditorHelpInstallation.Install(this);

    protected override void Uninstall()
    {
        _installation?.Uninstall();
        _installation = null;
    }
}
#endif
```

The entry point must be compiled into the game: `Install` reads the host's own assembly, and that is how
it finds the game's key classes and scripts.

A C# rebuild under an open editor calls neither `_EnterTree` nor `_ExitTree`. `ReloadSafeEditorPlugin`
uninstalls before the reload and installs again after it.

## Adding to it

- **A key class:** put `[BBKeyClass]` on the static class. Its public `StringName` fields join the list.
- **A check's words:** override `RowText`. It is read on half-filled Resources, so an empty slot must read
  as words too, and it may use nothing that needs a running game. `RowWords` holds the shared wording.
- **A number and a stat elsewhere:** `NumberField` is the controls without any Resource behind them.

## Limits

- The number row leaves a richer definition, or one saved in its own file, to the ordinary Resource row.
  `…`, then "Edit as a resource", switches to that row by hand, which is also where a slot is cleared.
- Entries of a list or dictionary keep their ordinary rows for keys and numbers. Row names reach them.
- A signal here connects only through `new Callable(this, MethodName.X)`. The remarks on
  `DocTooltipInstallation` say why a lambda or `+=` can crash the editor on a rebuild.
