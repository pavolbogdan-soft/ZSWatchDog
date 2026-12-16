using System.Diagnostics;
using ZSWatchDog.Models;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Read-only list of the detection history (newest first) with a filter by target and by event kind.
/// The last column shows why the target got its route (entries from before v1.7.0 have none).
/// A details panel below the list shows the whole selected entry, with the reason split into one line per part.
/// Updates itself when <see cref="DetectionHistoryService.Changed"/> fires.
/// </summary>
internal sealed class DetectionHistoryForm : Form
{
    /// <summary>Rows shown at most, so a long history does not slow the window down.</summary>
    private const int MaxShownRows = 5_000;

    private const string AllTargets = "Všetky ciele";
    private const string ZscalerOnly = "(len stav Zscaleru)";

    private static readonly (string Text, DetectionHistoryKind? Kind)[] KindFilters =
    [
        ("Všetky udalosti", null),
        ("Zmeny trasy", DetectionHistoryKind.RouteChange),
        ("Nové spojenia", DetectionHistoryKind.ConnectionStarted),
        ("Východiskový stav", DetectionHistoryKind.Baseline),
        ("Zmeny stavu Zscaleru", DetectionHistoryKind.ZscalerStatusChange),
    ];

    private readonly DetectionHistoryService _history;
    private readonly ComboBox _targetCombo;
    private readonly ComboBox _kindCombo;
    private readonly ListView _listView;
    private readonly Label _footerLabel;
    private readonly Label _disabledLabel;
    private readonly TextBox _detailsBox;
    private readonly ToolTip _toolTip = new();

    /// <summary>All entries matching the current filter (oldest first), not capped by <see cref="MaxShownRows"/>.</summary>
    private List<DetectionHistoryEntry> _matching = [];

    public DetectionHistoryForm(DetectionHistoryService history, string? target = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        _history = history;

        Text = "ZSWatchDog – história detekcií";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = true;
        MaximizeBox = true;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(1180, 680);
        MinimumSize = new Size(560, 400);
        Padding = new Padding(10);

        var filters = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8),
        };
        _targetCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        _kindCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
        _kindCombo.Items.AddRange(KindFilters.Select(f => (object)f.Text).ToArray());
        _kindCombo.SelectedIndex = 0;
        filters.Controls.AddRange(
        [
            CreateLabel("Cieľ:"),
            _targetCombo,
            CreateLabel("Udalosť:"),
            _kindCombo,
        ]);

        _disabledLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Padding = new Padding(0, 0, 0, 6),
            Text = "História je vypnutá (Nastavenia → Uchovať históriu detekcií = 0 dní). Nové udalosti sa nezaznamenávajú.",
        };

        _listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            MultiSelect = true,
        };
        _listView.Columns.Add("Čas", 140);
        _listView.Columns.Add("Cieľ", 180);
        _listView.Columns.Add("Udalosť", 150);
        _listView.Columns.Add("Trasa", 200);
        _listView.Columns.Add("Spojenia", 70, HorizontalAlignment.Right);
        _listView.Columns.Add("Zscaler", 130);
        _listView.Columns.Add("Dôvod", 400);
        _listView.ShowItemToolTips = true;
        _listView.SelectedIndexChanged += (_, _) => ShowDetails();

        _detailsBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window,
            Font = new Font(FontFamily.GenericMonospace, 9F),
        };
        var detailsGroup = new GroupBox
        {
            Text = "Detail záznamu",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        detailsGroup.Controls.Add(_detailsBox);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            FixedPanel = FixedPanel.Panel2,
            Panel1MinSize = 100,
        };
        split.Panel1.Controls.Add(_listView);
        split.Panel2.Controls.Add(detailsGroup);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(0, 8, 0, 0),
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _footerLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left, AutoEllipsis = true };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
        };
        var closeButton = new Button { Text = "Zavrieť", AutoSize = true, DialogResult = DialogResult.Cancel };
        closeButton.Click += (_, _) => Close();
        var clearButton = new Button { Text = "Vymazať históriu...", AutoSize = true };
        clearButton.Click += (_, _) => ConfirmAndClear();
        var folderButton = new Button { Text = "Otvoriť priečinok", AutoSize = true };
        folderButton.Click += (_, _) => OpenFolder();
        var exportButton = new Button { Text = "Exportovať...", AutoSize = true };
        _toolTip.SetToolTip(
            exportButton, "Uloží všetky záznamy podľa aktuálneho filtra (aj nad limit zobrazených riadkov) do CSV alebo JSON.");
        exportButton.Click += (_, _) => Export();
        buttons.Controls.AddRange([closeButton, clearButton, folderButton, exportButton]);
        bottom.Controls.Add(_footerLabel, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        CancelButton = closeButton;

        Controls.Add(split);
        Controls.Add(bottom);
        Controls.Add(_disabledLabel);
        Controls.Add(filters);

        RefreshTargets(target);
        _targetCombo.SelectedIndexChanged += (_, _) => RefreshList();
        _kindCombo.SelectedIndexChanged += (_, _) => RefreshList();
        _history.Changed += OnHistoryChanged;
        RefreshList();

        // The splitter can only be placed once the container has its final size.
        Load += (_, _) =>
        {
            split.Panel2MinSize = 90;
            split.SplitterDistance = Math.Max(split.Panel1MinSize, split.Height - 190);
        };
    }

    /// <summary>Selects a target in the filter (e.g. when opened again from the overview).</summary>
    public void SelectTarget(string? target)
    {
        RefreshTargets(target);
        RefreshList();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _history.Changed -= OnHistoryChanged;
            _toolTip.Dispose();
            _detailsBox.Font.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        RefreshTargets(_targetCombo.SelectedItem as string);
        RefreshList();
    }

    /// <summary>Fills the target filter with every target in the history and keeps (or sets) the selection.</summary>
    private void RefreshTargets(string? select)
    {
        List<string> targets = _history.Entries
            .Where(e => e.Target is not null)
            .Select(e => e.Target!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (select is not null && select != AllTargets && select != ZscalerOnly &&
            !targets.Contains(select, StringComparer.OrdinalIgnoreCase))
        {
            targets.Add(select);
            targets.Sort(StringComparer.OrdinalIgnoreCase);
        }

        List<object> items = [AllTargets, ZscalerOnly, .. targets];
        bool same = _targetCombo.Items.Count == items.Count &&
                    items.Select((item, i) => Equals(_targetCombo.Items[i], item)).All(x => x);
        if (!same)
        {
            _targetCombo.BeginUpdate();
            _targetCombo.Items.Clear();
            _targetCombo.Items.AddRange(items.ToArray());
            _targetCombo.EndUpdate();
        }

        int index = select is null
            ? 0
            : items.FindIndex(i => string.Equals((string)i, select, StringComparison.OrdinalIgnoreCase));
        _targetCombo.SelectedIndex = Math.Max(index, 0);
    }

    private void RefreshList()
    {
        string target = _targetCombo.SelectedItem as string ?? AllTargets;
        DetectionHistoryKind? kind = KindFilters[Math.Max(_kindCombo.SelectedIndex, 0)].Kind;

        IEnumerable<DetectionHistoryEntry> query = _history.Entries;
        if (target == ZscalerOnly)
        {
            query = query.Where(e => e.Kind == DetectionHistoryKind.ZscalerStatusChange);
        }
        else if (target != AllTargets)
        {
            query = query.Where(e => string.Equals(e.Target, target, StringComparison.OrdinalIgnoreCase));
        }

        if (kind is { } k)
        {
            query = query.Where(e => e.Kind == k);
        }

        List<DetectionHistoryEntry> matching = query.ToList();
        _matching = matching;

        // The list is rebuilt after every new history event; keep the selected entries selected.
        var selected = _listView.SelectedItems.Cast<ListViewItem>()
            .Select(i => (DetectionHistoryEntry)i.Tag!)
            .ToHashSet();
        var focused = _listView.FocusedItem?.Tag as DetectionHistoryEntry;
        _listView.BeginUpdate();
        try
        {
            _listView.Items.Clear();
            for (int i = matching.Count - 1; i >= 0 && matching.Count - i <= MaxShownRows; i--)
            {
                ListViewItem item = _listView.Items.Add(CreateItem(matching[i]));
                if (selected.Contains(matching[i]))
                {
                    item.Selected = true;
                }

                if (focused is not null && matching[i] == focused)
                {
                    item.Focused = true;
                }
            }
        }
        finally
        {
            _listView.EndUpdate();
        }

        ShowDetails();

        _disabledLabel.Visible = !_history.Enabled;
        string shown = matching.Count > MaxShownRows
            ? $"Zobrazených posledných {MaxShownRows} z {matching.Count} záznamov"
            : $"Záznamov: {matching.Count}";
        _footerLabel.Text = $"{shown} (spolu {_history.Entries.Count}). Súbor: {_history.HistoryFilePath}";
    }

    private static ListViewItem CreateItem(DetectionHistoryEntry entry)
    {
        var item = new ListViewItem(entry.At.ToString("yyyy-MM-dd HH:mm:ss")) { Tag = entry };
        item.SubItems.Add(entry.Target ?? "Zscaler");
        item.SubItems.Add(entry.EventText);
        item.SubItems.Add(entry.RouteText);
        item.SubItems.Add(entry.Kind == DetectionHistoryKind.ZscalerStatusChange ? "" : entry.ConnectionCount.ToString());
        item.SubItems.Add(entry.ZscalerText);
        item.SubItems.Add(entry.Note ?? "–");
        item.ToolTipText = entry.Note ?? string.Empty;

        // Highlight what went through the tunnel, the case the app warns about.
        if (entry.Route == TargetRoute.ThroughTunnel ||
            (entry.Kind == DetectionHistoryKind.ZscalerStatusChange && entry.Zscaler == ZscalerStatus.Red))
        {
            item.ForeColor = Color.Firebrick;
        }
        else if (entry.Route == TargetRoute.Intercepted)
        {
            item.ForeColor = Color.DarkOrchid;
        }
        else if (entry.Kind == DetectionHistoryKind.Baseline && entry.ConnectionCount == 0)
        {
            item.ForeColor = SystemColors.GrayText;
        }

        return item;
    }

    /// <summary>Shows the focused (or first) selected entry in the details panel.</summary>
    private void ShowDetails()
    {
        ListViewItem? item = _listView.FocusedItem is { Selected: true } focused
            ? focused
            : _listView.SelectedItems.Cast<ListViewItem>().FirstOrDefault();
        string text = item?.Tag is DetectionHistoryEntry entry
            ? FormatDetails(entry, _listView.SelectedItems.Count)
            : "Kliknite na záznam v zozname a tu sa zobrazia jeho podrobnosti.";
        if (_detailsBox.Text != text)
        {
            _detailsBox.Text = text;
        }
    }

    /// <summary>All fields of one entry, one per line; the reason is split at "; " into a bulleted list.</summary>
    internal static string FormatDetails(DetectionHistoryEntry entry, int selectedCount = 1)
    {
        string nl = Environment.NewLine;
        var lines = new List<string>
        {
            $"{"Čas:",-12}{entry.At:yyyy-MM-dd HH:mm:ss}",
            $"{"Cieľ:",-12}{entry.Target ?? "– (stav Zscaleru)"}",
            $"{"Udalosť:",-12}{entry.EventText}",
        };

        if (entry.Kind == DetectionHistoryKind.ZscalerStatusChange)
        {
            lines.Add($"{"Zscaler:",-12}{entry.ZscalerText}");
        }
        else
        {
            lines.Add($"{"Trasa:",-12}{entry.RouteText}" +
                      (entry.Route is { } route ? $" ({RouteMeaning(route)})" : string.Empty));
            lines.Add($"{"Spojenia:",-12}{entry.ConnectionCount}");
            lines.Add($"{"Zscaler:",-12}{entry.ZscalerText}");
        }

        string label = entry.Kind == DetectionHistoryKind.ZscalerStatusChange ? "Indikátory" : "Dôvod";
        if (string.IsNullOrWhiteSpace(entry.Note))
        {
            lines.Add($"{label + ":",-12}– (záznam zo staršej verzie bez dôvodu)");
        }
        else
        {
            lines.Add($"{label}:");
            lines.AddRange(entry.Note
                .Split("; ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => $"  • {part}"));
        }

        if (selectedCount > 1)
        {
            lines.Add(string.Empty);
            lines.Add($"(vybraných záznamov: {selectedCount}, zobrazený je ten s fokusom)");
        }

        return string.Join(nl, lines);
    }

    private static string RouteMeaning(TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => "ide cez Zscaler tunel, Zscaler ho vidí",
        TargetRoute.OutsideTunnel => "ide priamo, mimo Zscaleru",
        TargetRoute.Intercepted => "Zscaler spojenie na PC zachytil; či išlo do firemného cloudu, sa zistiť nedalo",
        _ => "nedalo sa zistiť, či ide cez Zscaler",
    };

    /// <summary>Exports the filtered entries, newest first like the list.</summary>
    private void Export()
    {
        List<DetectionHistoryEntry> entries = Enumerable.Reverse(_matching).ToList();
        string filter = $"Cieľ: {_targetCombo.SelectedItem as string ?? AllTargets}; " +
                        $"Udalosť: {KindFilters[Math.Max(_kindCombo.SelectedIndex, 0)].Text}";
        ExportDialog.Run(
            this,
            "zswatchdog-historia",
            "históriu detekcií",
            (path, format) => ExportService.ExportHistory(path, format, entries, filter));
    }

    private void ConfirmAndClear()
    {
        DialogResult answer = MessageBox.Show(
            this,
            "Naozaj chcete vymazať celú históriu detekcií?",
            Text,
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes && !_history.Clear())
        {
            MessageBox.Show(
                this,
                $"Súbor histórie sa nepodarilo zmazať:{Environment.NewLine}{_history.HistoryFilePath}",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OpenFolder()
    {
        try
        {
            string path = _history.HistoryFilePath;
            string directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            var startInfo = File.Exists(path)
                ? new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
                : new ProcessStartInfo("explorer.exe", $"\"{directory}\"");
            startInfo.UseShellExecute = true;
            Process.Start(startInfo)?.Dispose();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ZSWatchDog: failed to open history folder: {ex}");
        }
    }

    private static Label CreateLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(3, 7, 3, 3),
    };
}
