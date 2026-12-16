using ZSWatchDog.Models;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Settings dialog: watched domains/IPs with their current route (through tunnel / outside / unknown),
/// check interval, notifications and autostart.
/// </summary>
internal sealed class SettingsForm : Form
{
    /// <summary>Delay after the last keystroke before the state list follows the edited targets.</summary>
    private const int TargetEditDebounceMilliseconds = 400;

    private readonly System.ComponentModel.Container components = new();
    private readonly TextBox _targetsTextBox;
    private readonly CheckBox _defaultsCheckBox;
    private readonly Label _statesLabel;
    private readonly ListView _statesListView;
    private readonly System.Windows.Forms.Timer _editDebounceTimer;
    private readonly TargetRouteTracker _routeTracker;
    private readonly HashSet<string> _savedTargets;
    private TargetsSnapshot _snapshot = TargetsSnapshot.Empty;
    private readonly NumericUpDown _intervalUpDown;
    private readonly CheckBox _notificationsCheckBox;
    private readonly CheckBox _routeChangesCheckBox;
    private readonly NumericUpDown _cooldownUpDown;
    private readonly NumericUpDown _historyUpDown;
    private readonly CheckBox _startupCheckBox;
    private readonly AppConfig _original;
    private readonly Font _monospaceFont = new(FontFamily.GenericMonospace, 9.5F);

    /// <param name="config">Current configuration.</param>
    /// <param name="startWithWindows">Whether autostart is currently enabled.</param>
    /// <param name="routeTracker">Source of the confirmed route of every watched target (read on the UI thread).</param>
    public SettingsForm(AppConfig config, bool startWithWindows, TargetRouteTracker routeTracker)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(routeTracker);
        _original = config.Clone();
        _routeTracker = routeTracker;
        _savedTargets = config.EffectiveTargets
            .Select(ZscalerDetectorService.NormalizeTarget)
            .Where(t => t.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Text = "ZSWatchDog – nastavenia";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(620, 680);
        MinimumSize = new Size(480, 560);
        Padding = new Padding(10);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 12,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // targets label
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45F));   // targets box
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // include defaults
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // states label
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55F));   // states list
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // interval
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // notifications
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // route changes
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // cooldown
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // history retention
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // startup
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // buttons

        var targetsLabel = new Label
        {
            Text = "Vlastné sledované domény / IP adresy (každá na novom riadku):",
            AutoSize = true,
            Margin = new Padding(3, 3, 3, 6),
        };
        layout.Controls.Add(targetsLabel, 0, 0);
        layout.SetColumnSpan(targetsLabel, 2);

        _targetsTextBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = _monospaceFont,
            Text = string.Join(Environment.NewLine, config.WatchedTargets),
        };
        layout.Controls.Add(_targetsTextBox, 0, 1);
        layout.SetColumnSpan(_targetsTextBox, 2);

        _defaultsCheckBox = new CheckBox
        {
            Text = $"Sledovať aj predvolené ciele aplikácie ({AppConfig.DefaultTargets.Count})",
            Checked = config.IncludeDefaultTargets != false,
            AutoSize = true,
            Margin = new Padding(3, 6, 3, 3),
        };
        new ToolTip(components).SetToolTip(_defaultsCheckBox, string.Join(Environment.NewLine, AppConfig.DefaultTargets));
        _defaultsCheckBox.CheckedChanged += (_, _) => RefreshTargetStates();
        layout.Controls.Add(_defaultsCheckBox, 0, 2);
        layout.SetColumnSpan(_defaultsCheckBox, 2);

        _statesLabel = new Label
        {
            AutoSize = true,
            Margin = new Padding(3, 10, 3, 6),
        };
        layout.Controls.Add(_statesLabel, 0, 3);
        layout.SetColumnSpan(_statesLabel, 2);

        _statesListView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            MultiSelect = false,
            ShowItemToolTips = true,
        };
        _statesListView.Columns.Add("Cieľ", 170);
        _statesListView.Columns.Add("Aktuálny stav", 180);
        _statesListView.Columns.Add("Spojenia", 65, HorizontalAlignment.Right);
        _statesListView.Columns.Add("Posledná zmena trasy", 170);
        _statesListView.Columns.Add("Zdroj", 80);
        layout.Controls.Add(_statesListView, 0, 4);
        layout.SetColumnSpan(_statesListView, 2);

        _editDebounceTimer = new System.Windows.Forms.Timer(components) { Interval = TargetEditDebounceMilliseconds };
        _editDebounceTimer.Tick += (_, _) =>
        {
            _editDebounceTimer.Stop();
            RefreshTargetStates();
        };
        _targetsTextBox.TextChanged += (_, _) =>
        {
            _editDebounceTimer.Stop();
            _editDebounceTimer.Start();
        };

        layout.Controls.Add(CreateRowLabel("Interval kontroly (sekundy):"), 0, 5);
        _intervalUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinCheckIntervalSeconds,
            Maximum = AppConfig.MaxCheckIntervalSeconds,
            Value = Math.Clamp(config.CheckIntervalSeconds, AppConfig.MinCheckIntervalSeconds, AppConfig.MaxCheckIntervalSeconds),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_intervalUpDown, 1, 5);

        _notificationsCheckBox = new CheckBox
        {
            Text = "Zobrazovať upozornenia",
            Checked = config.ShowNotifications,
            AutoSize = true,
            Margin = new Padding(3, 8, 3, 3),
        };
        layout.Controls.Add(_notificationsCheckBox, 0, 6);
        layout.SetColumnSpan(_notificationsCheckBox, 2);

        _routeChangesCheckBox = new CheckBox
        {
            Text = "Upozorniť aj na zmenu trasy cieľa (cez tunel / mimo / neurčené)",
            Checked = config.NotifyRouteChanges,
            AutoSize = true,
            Margin = new Padding(23, 3, 3, 3),
        };
        layout.Controls.Add(_routeChangesCheckBox, 0, 7);
        layout.SetColumnSpan(_routeChangesCheckBox, 2);

        layout.Controls.Add(CreateRowLabel("Pauza medzi upozorneniami na spojenie (minúty):"), 0, 8);
        _cooldownUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinCooldownMinutes,
            Maximum = AppConfig.MaxCooldownMinutes,
            Value = Math.Clamp(config.NotificationCooldownMinutes, AppConfig.MinCooldownMinutes, AppConfig.MaxCooldownMinutes),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_cooldownUpDown, 1, 8);

        layout.Controls.Add(CreateRowLabel("Uchovať históriu detekcií (dni, 0 = vypnuté):"), 0, 9);
        _historyUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinHistoryRetentionDays,
            Maximum = AppConfig.MaxHistoryRetentionDays,
            Value = Math.Clamp(config.HistoryRetentionDays, AppConfig.MinHistoryRetentionDays, AppConfig.MaxHistoryRetentionDays),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_historyUpDown, 1, 9);

        _startupCheckBox = new CheckBox
        {
            Text = "Spustiť po štarte Windows",
            Checked = startWithWindows,
            AutoSize = true,
            Margin = new Padding(3, 8, 3, 3),
        };
        layout.Controls.Add(_startupCheckBox, 0, 10);
        layout.SetColumnSpan(_startupCheckBox, 2);

        var okButton = new Button { Text = "Uložiť", DialogResult = DialogResult.OK, AutoSize = true };
        var cancelButton = new Button { Text = "Zrušiť", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 0),
        };
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(okButton);
        layout.Controls.Add(buttons, 0, 11);
        layout.SetColumnSpan(buttons, 2);

        _notificationsCheckBox.CheckedChanged += (_, _) => UpdateNotificationControls();
        UpdateNotificationControls();

        AcceptButton = okButton;
        CancelButton = cancelButton;
        Controls.Add(layout);
        RefreshTargetStates();
    }

    /// <summary>
    /// Shows the latest check in the state list. Called by the tray context after every check
    /// while the dialog is open; must be called on the UI thread.
    /// </summary>
    public void UpdateTargetStates(TargetsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshot = snapshot;
        RefreshTargetStates();
    }

    /// <summary>The edited configuration; valid after the dialog returns <see cref="DialogResult.OK"/>.</summary>
    public AppConfig ResultConfig
    {
        get
        {
            AppConfig result = _original.Clone();
            result.CheckIntervalSeconds = (int)_intervalUpDown.Value;
            result.ShowNotifications = _notificationsCheckBox.Checked;
            result.NotifyRouteChanges = _routeChangesCheckBox.Checked;
            result.NotificationCooldownMinutes = (int)_cooldownUpDown.Value;
            result.HistoryRetentionDays = (int)_historyUpDown.Value;
            result.IncludeDefaultTargets = _defaultsCheckBox.Checked;
            result.WatchedTargets = _targetsTextBox.Lines
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();
            result.Normalize();
            return result;
        }
    }

    public bool StartWithWindows => _startupCheckBox.Checked;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            components.Dispose();
            _monospaceFont.Dispose();
        }
    }

    /// <summary>
    /// Rebuilds the state list from the default targets (when included) and the targets currently typed in the text box,
    /// so a target that was just added (not saved or not checked yet) shows up as unknown.
    /// </summary>
    private void RefreshTargetStates()
    {
        string time = _snapshot.TakenAt == DateTime.MinValue ? "–" : _snapshot.TakenAt.ToString("HH:mm:ss");
        _statesLabel.Text =
            $"Aktuálny stav cieľov (posledná kontrola {time}; zmena trasy platí po {TargetRouteTracker.ConfirmationChecks} kontrolách):";

        List<string> targets = AppConfig.CombineTargets(_defaultsCheckBox.Checked, _targetsTextBox.Lines)
            .Select(ZscalerDetectorService.NormalizeTarget)
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        string? selected = _statesListView.SelectedItems.Count == 1 ? _statesListView.SelectedItems[0].Text : null;

        _statesListView.BeginUpdate();
        try
        {
            _statesListView.Items.Clear();
            foreach (string target in targets)
            {
                _statesListView.Items.Add(CreateStateItem(target, selected));
            }
        }
        finally
        {
            _statesListView.EndUpdate();
        }
    }

    private ListViewItem CreateStateItem(string target, string? selected)
    {
        TargetRouteState? state = _routeTracker.GetState(target);
        TargetObservation? observation = _snapshot.Targets
            .FirstOrDefault(t => string.Equals(t.Target, target, StringComparison.OrdinalIgnoreCase));

        var item = new ListViewItem(target)
        {
            Selected = string.Equals(target, selected, StringComparison.OrdinalIgnoreCase),
        };

        if (state is null)
        {
            bool saved = _savedTargets.Contains(target);
            item.SubItems.Add(saved ? "neznámy (čaká na kontrolu)" : "neznámy (nový, po uložení)");
            item.SubItems.Add("–");
            item.SubItems.Add("–");
            item.SubItems.Add(SourceText(target));
            item.ToolTipText = saved
                ? "Cieľ ešte nebol skontrolovaný; stav sa zobrazí po najbližšej kontrole."
                : "Cieľ ešte nie je uložený; skontroluje sa po kliknutí na Uložiť.";
            item.ForeColor = SystemColors.GrayText;
            return item;
        }

        string stateText = state.Pending is { } pending
            ? $"{state.Confirmed.ToDisplayText()} (overuje sa: {pending.ToDisplayText()})"
            : state.Confirmed.ToDisplayText();
        item.SubItems.Add(stateText);
        item.SubItems.Add(observation?.ConnectionCount.ToString() ?? "–");
        item.SubItems.Add(_routeTracker.LastChanges.TryGetValue(target, out TargetRouteChange? change)
            ? $"{change.At:HH:mm:ss} {change.Transition}"
            : "–");
        item.SubItems.Add(SourceText(target));
        item.ToolTipText = observation?.Note ?? string.Empty;
        item.ForeColor = ColorFor(state.Confirmed);
        return item;
    }

    /// <summary>"predvolený" for a built-in target that is included, otherwise "vlastný".</summary>
    private string SourceText(string target) =>
        _defaultsCheckBox.Checked && AppConfig.DefaultTargets.Any(d =>
            string.Equals(ZscalerDetectorService.NormalizeTarget(d), target, StringComparison.OrdinalIgnoreCase))
            ? "predvolený"
            : "vlastný";

    /// <summary>
    /// Through tunnel is red as in the history window; intercepted by Zscaler is purple; outside is green;
    /// undetermined is orange.
    /// </summary>
    private static Color ColorFor(TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => Color.Firebrick,
        TargetRoute.OutsideTunnel => Color.ForestGreen,
        TargetRoute.Intercepted => Color.DarkOrchid,
        _ => Color.DarkOrange,
    };

    private void UpdateNotificationControls()
    {
        _routeChangesCheckBox.Enabled = _notificationsCheckBox.Checked;
        _cooldownUpDown.Enabled = _notificationsCheckBox.Checked;
    }

    private static Label CreateRowLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 8, 10, 3),
    };
}
