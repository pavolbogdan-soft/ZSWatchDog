using ZSWatchDog.Models;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Read-only overview of the watched targets, grouped into Through tunnel / Intercepted by Zscaler / Outside tunnel / Undetermined.
/// Refreshed by the tray context after every check.
/// </summary>
internal sealed class TargetsOverviewForm : Form
{
    private readonly System.ComponentModel.Container components = new();
    private readonly Label _headerLabel;
    private readonly ListView _listView;
    private readonly ListViewGroup _throughGroup = new("through", "Cez Zscaler tunel");
    private readonly ListViewGroup _interceptedGroup = new("intercepted", "Zachytené Zscalerom");
    private readonly ListViewGroup _outsideGroup = new("outside", "Mimo tunela");
    private readonly ListViewGroup _undeterminedGroup = new("undetermined", "Neurčené");
    private ZscalerDetectionResult? _status;
    private TargetsSnapshot _snapshot = TargetsSnapshot.Empty;
    private IReadOnlyDictionary<string, TargetRouteChange> _lastChanges = new Dictionary<string, TargetRouteChange>();

    /// <param name="refreshRequested">Runs a new check.</param>
    /// <param name="historyRequested">Opens the detection history, filtered to the given target (or all when null).</param>
    public TargetsOverviewForm(Action refreshRequested, Action<string?> historyRequested)
    {
        ArgumentNullException.ThrowIfNull(refreshRequested);
        ArgumentNullException.ThrowIfNull(historyRequested);

        Text = "ZSWatchDog – prehľad cieľov";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = true;
        MaximizeBox = true;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(1030, 420);
        MinimumSize = new Size(560, 300);
        Padding = new Padding(10);

        _headerLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 0, 0, 8),
            Text = "Zisťujem stav…",
        };

        _listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            MultiSelect = true,
            ShowGroups = true,
            ShowItemToolTips = true,
        };
        var toolTip = new ToolTip(components);
        toolTip.SetToolTip(_listView, "Dvojklik na cieľ otvorí jeho históriu detekcií.");
        _listView.Columns.Add("Cieľ", 170);
        _listView.Columns.Add("Spojenia", 70, HorizontalAlignment.Right);
        _listView.Columns.Add("Adaptér", 150);
        _listView.Columns.Add("IP adresy", 220);
        _listView.Columns.Add("Posledná zmena trasy", 210);
        _listView.Columns.Add("Poznámka", 300);
        _listView.Groups.AddRange([_throughGroup, _interceptedGroup, _outsideGroup, _undeterminedGroup]);
        _listView.ItemActivate += (_, _) => historyRequested(_listView.FocusedItem?.Text);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 0),
        };
        var closeButton = new Button { Text = "Zavrieť", AutoSize = true, DialogResult = DialogResult.Cancel };
        closeButton.Click += (_, _) => Close();
        var refreshButton = new Button { Text = "Obnoviť", AutoSize = true };
        refreshButton.Click += (_, _) => refreshRequested();
        var historyButton = new Button { Text = "História...", AutoSize = true };
        historyButton.Click += (_, _) => historyRequested(
            _listView.SelectedItems.Count == 1 ? _listView.SelectedItems[0].Text : null);
        var exportButton = new Button { Text = "Exportovať...", AutoSize = true };
        toolTip.SetToolTip(exportButton, "Uloží všetky ciele z prehľadu do súboru CSV alebo JSON.");
        exportButton.Click += (_, _) => Export();
        buttons.Controls.AddRange([closeButton, refreshButton, historyButton, exportButton]);

        CancelButton = closeButton;

        Controls.Add(_listView);
        Controls.Add(buttons);
        Controls.Add(_headerLabel);
    }

    /// <summary>Replaces the content with a new snapshot. Must be called on the UI thread.</summary>
    public void UpdateSnapshot(
        ZscalerDetectionResult? status,
        TargetsSnapshot snapshot,
        IReadOnlyDictionary<string, TargetRouteChange> lastChanges)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(lastChanges);
        _status = status;
        _snapshot = snapshot;
        _lastChanges = lastChanges;

        string zscaler = status?.Description ?? "Zisťujem stav…";
        string adapter = snapshot.ZscalerAdapter is { } name
            ? $"virtuálny adaptér Zscaler: {name}"
            : "virtuálny adaptér Zscaler: nenájdený";
        string time = snapshot.TakenAt == DateTime.MinValue ? "–" : snapshot.TakenAt.ToString("HH:mm:ss");
        _headerLabel.Text =
            $"{zscaler}; {adapter}" + Environment.NewLine +
            $"{TrayApplicationContext.FormatSummary(snapshot)}   (aktualizované {time}, len pasívne čítanie spojení a smerovania)";

        HashSet<string> selected = _listView.SelectedItems.Cast<ListViewItem>().Select(i => i.Text).ToHashSet();

        _listView.BeginUpdate();
        try
        {
            _listView.Items.Clear();
            foreach (TargetObservation target in snapshot.Targets
                         .OrderByDescending(t => t.ConnectionCount > 0)
                         .ThenBy(t => t.Target, StringComparer.OrdinalIgnoreCase))
            {
                var item = new ListViewItem(target.Target, GroupFor(target.Route))
                {
                    ToolTipText = target.Note,
                    Selected = selected.Contains(target.Target),
                };
                item.SubItems.Add(target.ConnectionCount.ToString());
                item.SubItems.Add(string.Join(", ", target.Adapters));
                item.SubItems.Add(string.Join(", ", target.Addresses));
                item.SubItems.Add(lastChanges.TryGetValue(target.Target, out TargetRouteChange? change)
                    ? $"{change.At:HH:mm:ss} {change.Transition}"
                    : "–");
                item.SubItems.Add(target.Note);
                if (target.ConnectionCount == 0)
                {
                    item.ForeColor = SystemColors.GrayText;
                }

                _listView.Items.Add(item);
            }

            _throughGroup.Header = $"Cez Zscaler tunel ({snapshot.Count(TargetRoute.ThroughTunnel)})";
            _interceptedGroup.Header = $"Zachytené Zscalerom – cez tunel alebo výnimkou, nevedno ({snapshot.Count(TargetRoute.Intercepted)})";
            _outsideGroup.Header = $"Mimo tunela ({snapshot.Count(TargetRoute.OutsideTunnel)})";
            _undeterminedGroup.Header = $"Neurčené ({snapshot.Count(TargetRoute.Undetermined)})";
        }
        finally
        {
            _listView.EndUpdate();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            components.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Export()
    {
        // Copy now: the tracker may replace its state while the save dialog is open.
        ZscalerDetectionResult? status = _status;
        TargetsSnapshot snapshot = _snapshot;
        var lastChanges = new Dictionary<string, TargetRouteChange>(_lastChanges, StringComparer.OrdinalIgnoreCase);
        ExportDialog.Run(
            this,
            "zswatchdog-ciele",
            "prehľad cieľov",
            (path, format) => ExportService.ExportTargets(path, format, status, snapshot, lastChanges));
    }

    private ListViewGroup GroupFor(TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => _throughGroup,
        TargetRoute.OutsideTunnel => _outsideGroup,
        TargetRoute.Intercepted => _interceptedGroup,
        _ => _undeterminedGroup,
    };
}
