using ZSWatchDog.Models;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Read-only overview of the watched targets, grouped into Through tunnel / Intercepted by Zscaler / Outside tunnel / Undetermined,
/// under a card with the Zscaler state in the info bubble's style. Refreshed by the tray context after every check.
/// </summary>
internal sealed class TargetsOverviewForm : Form
{
    private readonly System.ComponentModel.Container components = new();
    private const int RouteColumn = -1;   // the route is the section; only the stripe is coloured

    /// <summary>Sections in the order shown, with their heading (the count is added).</summary>
    private static readonly (TargetRoute Route, string Heading)[] Sections =
    [
        (TargetRoute.ThroughTunnel, "Cez Zscaler tunel"),
        (TargetRoute.Intercepted, "Zachytené Zscalerom – cez tunel alebo výnimkou, nevedno"),
        (TargetRoute.OutsideTunnel, "Mimo tunela"),
        (TargetRoute.Undetermined, "Neurčené"),
    ];

    private readonly InfoCardView _headerCard;
    private readonly ThemedListView _listView;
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
        Padding = new Padding(Theme.Padding);

        _headerCard = new InfoCardView
        {
            Dock = DockStyle.Top,
            Card = CreateHeaderCard(null, TargetsSnapshot.Empty),
        };
        _headerCard.SizeChanged += (_, _) => FitHeader();
        var headerGap = new Panel { Dock = DockStyle.Top, Height = Theme.Gap };

        _listView = new ThemedListView
        {
            Dock = DockStyle.Fill,
            MultiSelect = true,
            ShowItemToolTips = true,
            AccentColumn = RouteColumn,
        };
        var toolTip = Theme.StyleToolTip(new ToolTip(components));
        toolTip.SetToolTip(_listView, "Dvojklik na cieľ otvorí jeho históriu detekcií.");
        _listView.Columns.Add("Cieľ", 170);
        _listView.Columns.Add("Spojenia", 70, HorizontalAlignment.Right);
        _listView.Columns.Add("Adaptér", 150);
        _listView.Columns.Add("IP adresy", 220);
        _listView.Columns.Add("Posledná zmena trasy", 210);
        _listView.Columns.Add("Poznámka", 300);
        _listView.ItemActivate += (_, _) => historyRequested(_listView.FocusedItem?.Text);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, Theme.Gap, 0, 0),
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

        Controls.Add(Theme.Frame(_listView));
        Controls.Add(buttons);
        Controls.Add(headerGap);
        Controls.Add(_headerCard);
        Theme.Apply(this);
        Theme.Follow(this, () => UpdateSnapshot(_status, _snapshot, _lastChanges));
        Load += (_, _) => FitHeader();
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

        _headerCard.Card = CreateHeaderCard(status, snapshot);
        FitHeader();

        HashSet<string> selected = _listView.SelectedItems.Cast<ListViewItem>().Select(i => i.Text).ToHashSet();

        _listView.BeginUpdate();
        try
        {
            _listView.Items.Clear();
            ILookup<TargetRoute, TargetObservation> byRoute = snapshot.Targets.ToLookup(t => t.Route);
            foreach ((TargetRoute route, string heading) in Sections)
            {
                List<TargetObservation> targets = byRoute[route]
                    .OrderByDescending(t => t.ConnectionCount > 0)
                    .ThenBy(t => t.Target, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (targets.Count == 0)
                {
                    continue;   // like ListView groups: empty sections are not shown
                }

                _listView.AddSection($"{heading} ({targets.Count})", Theme.Current.RouteColor(route));
                foreach (TargetObservation target in targets)
                {
                    _listView.Items.Add(CreateItem(target, lastChanges, selected));
                }
            }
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

    private ListViewItem CreateItem(
        TargetObservation target, IReadOnlyDictionary<string, TargetRouteChange> lastChanges, HashSet<string> selected)
    {
        var item = new ListViewItem(target.Target)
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
        _listView.SetAccent(item, Theme.Current.RouteColor(target.Route));
        if (target.ConnectionCount == 0)
        {
            item.ForeColor = Theme.Current.DisabledForeground;
        }

        return item;
    }

    /// <summary>The Zscaler state as a card, with the same wording as the widget.</summary>
    private static InfoCard CreateHeaderCard(ZscalerDetectionResult? status, TargetsSnapshot snapshot)
    {
        string time = snapshot.TakenAt == DateTime.MinValue ? "–" : snapshot.TakenAt.ToString("HH:mm:ss");
        var fields = new List<KeyValuePair<string, string>>();
        if (status is not null)
        {
            fields.Add(new("Technicky", status.Description));
        }

        fields.Add(new("Virtuálny adaptér", snapshot.ZscalerAdapter ?? "nenájdený"));
        fields.Add(new("Ciele", TrayApplicationContext.FormatSummary(snapshot)));
        fields.Add(new("Aktualizované", $"{time} (len pasívne čítanie spojení a smerovania)"));
        return new InfoCard(
            FloatingWidgetForm.StatusTitle(status?.Status),
            Theme.Current.StatusColor(status?.Status),
            Badge: status?.Status.ToShortText(),
            Summary: FloatingWidgetForm.StatusExplanation(status?.Status),
            Fields: fields,
            Hint: "Dvojklik na cieľ otvorí jeho históriu detekcií.");
    }

    /// <summary>The header card is as tall as its content (it never scrolls).</summary>
    private void FitHeader()
    {
        int height = _headerCard.ContentHeight;
        if (_headerCard.Height != height)
        {
            _headerCard.Height = height;
        }
    }
}
