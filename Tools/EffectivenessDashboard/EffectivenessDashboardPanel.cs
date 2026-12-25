#if TOOLS
namespace Jmodot.Tools.EffectivenessDashboard;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.Combat.Effectiveness;
using Jmodot.Core.Identification;

/// <summary>
/// A grid of one effectiveness chart: attacker categories down, defender categories across. The game's plug-in
/// hands it where the chart is and which categories to show, and both are asked again on every Refresh.
/// </summary>
[Tool]
public partial class EffectivenessDashboardPanel : VBoxContainer
{
    private readonly Func<string?>? _findChartPath;
    private readonly Func<IReadOnlyList<Category>>? _loadCategories;

    // Held so a loaded chart's scripted rows are not collected while the grid shows them.
    private EffectivenessChart? _chart;

    // Provenance color coding, mirroring the SpellStat panel's Override/Inherited/Empty naming.
    private static readonly Color AuthoredColor = new(1.0f, 1.0f, 1.0f);
    private static readonly Color InheritedColor = new(0.6f, 0.6f, 0.6f);
    private static readonly Color DefaultColor = new(0.4f, 0.4f, 0.4f);

    // --- UI elements ---
    private Tree _nameTree = null!;
    private Tree _statTree = null!;
    private Label _errorLabel = null!;
    private PopupMenu _contextMenu = null!;
    private ConfirmationDialog _materializeDialog = null!;

    // --- Grid data (row-major: [attackerRow * defenderCount + defenderCol]) ---
    private GridCell[] _cells = Array.Empty<GridCell>();
    private int _defenderCount;

    // --- Scroll sync via internal VScrollBar ---
    private VScrollBar? _statVScroll;
    private VScrollBar? _nameVScroll;
    private bool _scrollWired;

    private const int MaterializeMenuId = 0;

    // The engine constructs this without arguments; such an instance shows nothing.
    public EffectivenessDashboardPanel()
    {
    }

    /// <param name="findChartPath">The path of the chart the game resolves with, or null when it has none.</param>
    /// <param name="loadCategories">The categories on both axes, in the order to show them.</param>
    public EffectivenessDashboardPanel(Func<string?> findChartPath, Func<IReadOnlyList<Category>> loadCategories)
    {
        _findChartPath = findChartPath;
        _loadCategories = loadCategories;
    }

    public override void _Ready()
    {
        BuildUI();
        LoadChart();
    }

    // --- UI Construction ---

    private void BuildUI()
    {
        // The chart is regenerated out-of-band by the seeder, so the grid needs an explicit reload
        // affordance — otherwise it shows the chart as it was when the editor started.
        var refreshButton = new Button
        {
            Text = "Refresh",
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            TooltipText = "Reload the effectiveness chart (after its file was rewritten)."
        };
        refreshButton.Pressed += LoadChart;
        AddChild(refreshButton);

        _errorLabel = new Label
        {
            Visible = false,
            Modulate = new Color(1.0f, 0.7f, 0.7f)
        };
        AddChild(_errorLabel);

        // Dual-tree layout: frozen attacker column + scrollable defender columns
        var tableArea = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill
        };

        _nameTree = new Tree
        {
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(180, 0)
        };
        tableArea.AddChild(_nameTree);

        _statTree = new Tree
        {
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _statTree.GuiInput += OnTreeGuiInput;
        tableArea.AddChild(_statTree);

        AddChild(tableArea);

        _contextMenu = new PopupMenu();
        _contextMenu.AddItem("Materialize cell… (visualize-only)", MaterializeMenuId);
        _contextMenu.IdPressed += OnContextMenuItemPressed;
        AddChild(_contextMenu);

        _materializeDialog = new ConfirmationDialog
        {
            Title = "Materialize Cell (visualize-only)",
            OkButtonText = "Understood",
            DialogText = "Materializing this inherited cell as an explicit chart row is a SEMANTIC change — for a multi-category participant it adds a distinct multiplicative factor even at the same displayed value. This dashboard is visualize-only, so confirming writes nothing. To author this row, add it to the chart, or to the table the chart is generated from."
        };
        AddChild(_materializeDialog);
    }

    // --- Scroll Sync ---

    public override void _Process(double delta)
    {
        if (!Visible)
        {
            return;
        }

        // Find VScrollBars once (they're internal children, persist across Clear/rebuild)
        if (!_scrollWired)
        {
            _statVScroll ??= FindTreeVScrollBar(_statTree);
            _nameVScroll ??= FindTreeVScrollBar(_nameTree);

            if (_statVScroll == null || _nameVScroll == null)
            {
                return;
            }

            _scrollWired = true;
        }

        // Sync: copy stat tree's VScrollBar value to name tree's VScrollBar
        if (!Mathf.IsEqualApprox((float)_statVScroll!.Value, (float)_nameVScroll!.Value, 0.5f))
        {
            _nameVScroll.Value = _statVScroll.Value;
        }
    }

    /// <summary>
    /// Finds the Tree's own VScrollBar among its direct internal children. Must NOT recurse — the
    /// Tree also contains a TextEdit with its own VScrollBar (for cell editing) which has max=0 and
    /// is not the real one.
    /// </summary>
    private static VScrollBar? FindTreeVScrollBar(Node tree)
    {
        for (int i = 0; i < tree.GetChildCount(true); i++)
        {
            if (tree.GetChild(i, true) is VScrollBar vsb)
            {
                return vsb;
            }
        }
        return null;
    }

    // --- Data Loading ---

    /// <summary>
    /// Loads the chart the game resolves with and draws it. Safe to call repeatedly; the Refresh button re-runs it.
    /// </summary>
    private void LoadChart()
    {
        if (_findChartPath == null || _loadCategories == null) { return; }

        _errorLabel.Visible = false;

        try
        {
            var path = _findChartPath();
            if (string.IsNullOrEmpty(path))
            {
                ShowError("This project wires no effectiveness chart.");
                return;
            }

            // CacheMode.Replace: a chart rewritten on disk by a tool stays cached otherwise, and Refresh would
            // keep drawing the old one.
            _chart = ResourceLoader.Load<EffectivenessChart>(path, cacheMode: ResourceLoader.CacheMode.Replace);
            if (_chart == null)
            {
                ShowError($"Failed to load an effectiveness chart from {path}.");
                return;
            }

            // Validate before rendering: a null row or a half-wired entry is exactly what this tool
            // exists to inspect, and the designer needs Validate's message, not a downstream NRE.
            _chart.Validate();
            RebuildGrid(_loadCategories(), _chart);
        }
        catch (Exception ex)
        {
            ShowError($"Failed to show the effectiveness chart: {ex.Message}");
        }
    }

    private void RebuildGrid(IReadOnlyList<Category> axes, EffectivenessChart chart)
    {
        if (axes.Count == 0)
        {
            ShowError("Effectiveness axis roster is empty.");
            return;
        }

        _cells = EffectivenessGridModel.BuildGrid(axes, chart).ToArray();
        _defenderCount = axes.Count;

        _nameTree.Clear();
        _statTree.Clear();

        _nameTree.Columns = 1;
        _nameTree.SetColumnExpand(0, true);
        _nameTree.SetColumnTitle(0, "Attacker");

        _statTree.Columns = _defenderCount;
        for (int c = 0; c < _defenderCount; c++)
        {
            _statTree.SetColumnTitle(c, axes[c].CategoryName);
            _statTree.SetColumnExpand(c, true);
            _statTree.SetColumnClipContent(c, true);
        }

        var nameRoot = _nameTree.CreateItem();
        var statRoot = _statTree.CreateItem();

        for (int row = 0; row < axes.Count; row++)
        {
            var nameItem = _nameTree.CreateItem(nameRoot);
            nameItem.SetText(0, axes[row].CategoryName);
            nameItem.SetTooltipText(0, axes[row].CategoryName);
            nameItem.SetMetadata(0, row);
            nameItem.SetCustomMinimumHeight(28);

            var statItem = _statTree.CreateItem(statRoot);
            statItem.SetMetadata(0, row);
            statItem.SetCustomMinimumHeight(28);

            for (int col = 0; col < _defenderCount; col++)
            {
                var cell = _cells[row * _defenderCount + col];
                statItem.SetText(col, FormatCell(cell));
                statItem.SetTooltipText(col, TooltipFor(cell));
                statItem.SetCustomColor(col, ColorFor(cell));
            }
        }
    }

    private static string FormatCell(GridCell cell) =>
        cell.Kind == EffectivenessCellKind.Immunity ? "IMMUNE" : FormatMultiplier(cell.Multiplier);

    private static string FormatMultiplier(float multiplier) => multiplier.ToString("0.0##");

    private static string TooltipFor(GridCell cell) =>
        $"{cell.Attacker.CategoryName} × {cell.Defender.CategoryName}: {FormatCell(cell)}";

    private static Color ColorFor(GridCell cell) => cell.Provenance switch
    {
        GridCellProvenance.Authored => AuthoredColor,
        GridCellProvenance.InheritedFromAncestor => InheritedColor,
        _ => DefaultColor,
    };

    private void ShowError(string message)
    {
        _errorLabel.Text = message;
        _errorLabel.Visible = true;
    }

    // --- Right-Click Context Menu (Materialize affordance, visualize-only) ---

    private void OnTreeGuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } mb)
        {
            return;
        }

        var item = _statTree.GetItemAtPosition(mb.Position);
        if (item == null)
        {
            return;
        }

        int col = _statTree.GetColumnAtPosition(mb.Position);
        if (col < 0 || col >= _defenderCount)
        {
            return;
        }

        int row = item.GetMetadata(0).AsInt32();
        if (row < 0 || row >= _cells.Length / Math.Max(1, _defenderCount))
        {
            return;
        }

        var cell = _cells[row * _defenderCount + col];
        if (!EffectivenessGridModel.MaterializingIsSemanticChange(cell))
        {
            return;
        }

        _contextMenu.Position = new Vector2I((int)mb.GlobalPosition.X, (int)mb.GlobalPosition.Y);
        _contextMenu.Popup();
    }

    private void OnContextMenuItemPressed(long id)
    {
        if (id != MaterializeMenuId)
        {
            return;
        }
        _materializeDialog.PopupCentered(new Vector2I(560, 220));
    }
}
#endif
