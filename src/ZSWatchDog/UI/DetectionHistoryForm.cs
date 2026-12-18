using System.Diagnostics;
using ZSWatchDog.Models;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Read-only list of the detection history (newest first) with a filter by target and by event kind.
/// The last column shows why the target got its route (entries from before v1.7.0 have none).
/// A details card below the list (same style as the widget's info bubble) shows the whole selected entry,
/// with the reason split into one line per part.
/// Updates itself when <see cref="DetectionHistoryService.Changed"/> fires.
/// </summary>
internal sealed class DetectionHistoryForm : Form
{
    /// <summary>Rows shown at most, so a long history does not slow the window down.</summary>
    private const int MaxShownRows = 5_000;

    private const int RouteColumn = 3;
    private const int ZscalerColumn = 5;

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
    private readonly ThemedComboBox _targetCombo;
    private readonly ThemedComboBox _kindCombo;
    private readonly ThemedListView _listView;
    private readonly Label _footerLabel;
    private readonly Label _disabledLabel;
    private readonly InfoCardView _detailsCard;
    private readonly SplitContainer _split;
    private readonly Panel _detailsPanel;

    /// <summary>The user dragged the splitter; from then on the details panel keeps the height they chose.</summary>
    private bool _userSizedDetails;

    private bool _fitting;

    /// <summary>Set after <see cref="Form.Load"/>: the panel is sized only once every control has its handle.</summary>
    private bool _loaded;
    private readonly ToolTip _toolTip = Theme.StyleToolTip(new ToolTip());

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
        Padding = new Padding(Theme.Padding);

        var filters = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, Theme.Gap),
        };
        _targetCombo = new ThemedComboBox { Width = 220 };
        _kindCombo = new ThemedComboBox { Width = 180 };
        _kindCombo.Items.AddRange(KindFilters.Select(f => (object)f.Text).ToArray());
        _kindCombo.SelectedIndex = 0;
        filters.Controls.AddRange(
        [
            Theme.CreateFieldLabel("Cieľ:"),
            _targetCombo,
            Theme.CreateFieldLabel("Udalosť:", new Padding(Theme.Padding, 7, 3, 3)),
            _kindCombo,
        ]);

        _disabledLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 0, 0, Theme.Gap),
            Text = "História je vypnutá (Nastavenia → Uchovať históriu detekcií = 0 dní). Nové udalosti sa nezaznamenávajú.",
        };

        _listView = new ThemedListView
        {
            Dock = DockStyle.Fill,
            MultiSelect = true,
            AccentColumn = RouteColumn,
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

        // Details: the selected entry as a card; fields on the left and the reason on the right when it is wide enough.
        _detailsCard = new InfoCardView
        {
            Dock = DockStyle.Fill,
            Placeholder = "Kliknite na záznam v zozname.",
        };
        Label detailsHeading = Theme.CreateSectionLabel("Detail vybraného záznamu");
        detailsHeading.Dock = DockStyle.Top;
        detailsHeading.Padding = new Padding(0, 0, 0, Theme.Gap);
        _detailsPanel = new Panel { Dock = DockStyle.Fill };
        _detailsPanel.Controls.Add(_detailsCard);
        _detailsPanel.Controls.Add(detailsHeading);

        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            FixedPanel = FixedPanel.Panel2,
            Panel1MinSize = 100,
            SplitterWidth = Theme.Padding,
        };
        _split.Panel1.Controls.Add(Theme.Frame(_listView));
        _split.Panel2.Controls.Add(_detailsPanel);
        _split.SplitterMoving += (_, _) => _userSizedDetails = true;
        _split.SizeChanged += (_, _) => FitDetails();

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(0, Theme.Gap, 0, 0),
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _footerLabel = Theme.CreateHintLabel();
        _footerLabel.Anchor = AnchorStyles.Left;
        _footerLabel.AutoEllipsis = true;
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

        Controls.Add(_split);
        Controls.Add(bottom);
        Controls.Add(_disabledLabel);
        Controls.Add(filters);
        Theme.MarkWarning(_disabledLabel);
        Theme.Apply(this);
        Theme.Follow(this, () =>
        {
            RefreshList();
            ShowDetails();
        });

        RefreshTargets(target);
        _targetCombo.SelectedIndexChanged += (_, _) => RefreshList();
        _kindCombo.SelectedIndexChanged += (_, _) => RefreshList();
        _history.Changed += OnHistoryChanged;
        RefreshList();

        // The splitter can only be placed once the container has its final size.
        Load += (_, _) =>
        {
            _split.Panel2MinSize = 90;
            _loaded = true;
            FitDetails();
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

    private ListViewItem CreateItem(DetectionHistoryEntry entry)
    {
        var item = new ListViewItem(entry.At.ToString("yyyy-MM-dd HH:mm:ss")) { Tag = entry };
        item.SubItems.Add(entry.Target ?? "Zscaler");
        item.SubItems.Add(entry.EventText);
        item.SubItems.Add(entry.RouteText);
        item.SubItems.Add(entry.Kind == DetectionHistoryKind.ZscalerStatusChange ? "" : entry.ConnectionCount.ToString());
        item.SubItems.Add(entry.ZscalerText);
        item.SubItems.Add(entry.Note ?? "–");
        item.ToolTipText = entry.Note ?? string.Empty;

        // The state as a stripe and coloured text: the route of a target, the new state of Zscaler.
        if (entry.Kind == DetectionHistoryKind.ZscalerStatusChange)
        {
            _listView.SetAccent(item, Theme.Current.StatusColor(entry.Zscaler), ZscalerColumn);
        }
        else if (entry.Route is { } route)
        {
            _listView.SetAccent(item, Theme.Current.RouteColor(route));
        }

        if (entry.Kind == DetectionHistoryKind.Baseline && entry.ConnectionCount == 0)
        {
            item.ForeColor = Theme.Current.DisabledForeground;
        }

        return item;
    }

    /// <summary>The selected entry as a card in the info bubble's style.</summary>
    internal static InfoCard CreateCard(DetectionHistoryEntry entry, int selectedCount = 1)
    {
        bool zscaler = entry.Kind == DetectionHistoryKind.ZscalerStatusChange;
        ThemePalette palette = Theme.Current;
        var fields = new List<KeyValuePair<string, string>>
        {
            new("Čas", entry.At.ToString("yyyy-MM-dd HH:mm:ss")),
            new("Udalosť", entry.EventText),
        };
        if (!zscaler)
        {
            fields.Add(new("Trasa", entry.RouteText));
            fields.Add(new("Spojenia", entry.ConnectionCount.ToString()));
        }

        fields.Add(new("Zscaler", entry.ZscalerText));
        if (selectedCount > 1)
        {
            fields.Add(new("Výber", $"vybraných {selectedCount}, zobrazený je ten s fokusom"));
        }

        return new InfoCard(
            Title: entry.Target ?? "Zscaler",
            Accent: zscaler
                ? palette.StatusColor(entry.Zscaler)
                : entry.Route is { } route ? palette.RouteColor(route) : palette.StatusUnknown,
            Badge: zscaler ? entry.Zscaler.ToShortText() : entry.Route?.ToDisplayText(),
            Summary: zscaler
                ? $"Stav Zscaleru sa zmenil: {entry.ZscalerText}."
                : entry.Route is { } r ? Capitalize(RouteMeaning(r)) + "." : null,
            Fields: fields,
            SectionTitle: zscaler ? "Indikátory stavu Zscaleru" : "Dôvod zaradenia",
            SectionText: FormatReason(entry),
            Hint: "Ctrl+C alebo pravé tlačidlo skopíruje záznam ako text.");
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>Shows the focused (or first) selected entry in the details card.</summary>
    private void ShowDetails()
    {
        ListViewItem? item = _listView.FocusedItem is { Selected: true } focused
            ? focused
            : _listView.SelectedItems.Cast<ListViewItem>().FirstOrDefault();
        if (item?.Tag is DetectionHistoryEntry entry)
        {
            int count = _listView.SelectedItems.Count;
            _detailsCard.Card = CreateCard(entry, count);
            _detailsCard.CopyText = FormatFields(entry, count) + Environment.NewLine + Environment.NewLine +
                                    (entry.Kind == DetectionHistoryKind.ZscalerStatusChange ? "Indikátory stavu Zscaleru:" : "Dôvod:") +
                                    Environment.NewLine + FormatReason(entry);
        }
        else
        {
            _detailsCard.Card = null;
            _detailsCard.CopyText = null;
        }

        FitDetails();
    }

    /// <summary>
    /// Sizes the details card to its content, up to 60 % of the list area; a longer card scrolls.
    /// Once the user drags the splitter, their height is kept.
    /// </summary>
    private void FitDetails()
    {
        if (_fitting || !_loaded || _split.Height <= 0)
        {
            return;
        }

        _fitting = true;
        try
        {
            if (!_userSizedDetails)
            {
                int chrome = _detailsPanel.Height - _detailsCard.Height;
                int content = Math.Min(_detailsCard.ContentHeight, _split.Height * 3 / 5);
                int wanted = Math.Max(_split.Panel2MinSize, content + chrome);
                int max = _split.Height - _split.SplitterWidth - _split.Panel1MinSize;
                int panel2 = Math.Min(wanted, Math.Max(_split.Panel2MinSize, max));
                int distance = _split.Height - _split.SplitterWidth - panel2;
                if (distance >= _split.Panel1MinSize && distance != _split.SplitterDistance)
                {
                    _split.SplitterDistance = distance;
                }
            }
        }
        finally
        {
            _fitting = false;
        }
    }

    /// <summary>Fields of one entry (without the reason), one per line with aligned labels.</summary>
    internal static string FormatFields(DetectionHistoryEntry entry, int selectedCount = 1)
    {
        var lines = new List<string>
        {
            $"{"Čas:",-10}{entry.At:yyyy-MM-dd HH:mm:ss}",
            $"{"Cieľ:",-10}{entry.Target ?? "– (stav Zscaleru)"}",
            $"{"Udalosť:",-10}{entry.EventText}",
        };

        if (entry.Kind != DetectionHistoryKind.ZscalerStatusChange)
        {
            lines.Add($"{"Trasa:",-10}{entry.RouteText}");
            if (entry.Route is { } route)
            {
                lines.Add($"{string.Empty,-10}{RouteMeaning(route)}");
            }

            lines.Add($"{"Spojenia:",-10}{entry.ConnectionCount}");
        }

        lines.Add($"{"Zscaler:",-10}{entry.ZscalerText}");
        if (selectedCount > 1)
        {
            lines.Add($"(vybraných {selectedCount}, zobrazený je ten s fokusom)");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The reason split at "; " into one bullet per part.</summary>
    internal static string FormatReason(DetectionHistoryEntry entry) =>
        string.IsNullOrWhiteSpace(entry.Note)
            ? "– (záznam zo staršej verzie bez dôvodu)"
            : string.Join(Environment.NewLine, entry.Note
                .Split("; ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => $"• {part}"));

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
}
