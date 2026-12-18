using ZSWatchDog.Models;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Settings dialog: watched domains/IPs with their current route (through tunnel / outside / unknown),
/// check interval, notifications, autostart and the colour theme (previewed live, reverted on Zrušiť).
/// </summary>
internal sealed class SettingsForm : Form
{
    /// <summary>Delay after the last keystroke before the state list follows the edited targets.</summary>
    private const int TargetEditDebounceMilliseconds = 400;

    /// <summary>"Aktuálny stav" column, drawn in the colour of the route.</summary>
    private const int StateColumn = 1;

    private readonly System.ComponentModel.Container components = new();
    private readonly TextBox _targetsTextBox;
    private readonly CheckBox _defaultsCheckBox;
    private readonly Label _statesLabel;
    private readonly ThemedListView _statesListView;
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
    private readonly ThemedComboBox _themeCombo;
    private readonly AppConfig _original;

    /// <summary>Items of the theme drop-down, in this order.</summary>
    private static readonly (AppTheme Theme, string Text)[] ThemeChoices =
    [
        (AppTheme.System, "Podľa systému Windows"),
        (AppTheme.Dark, "Tmavá"),
        (AppTheme.Light, "Svetlá"),
    ];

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
        ClientSize = new Size(640, 840);
        MinimumSize = new Size(500, 700);
        Padding = new Padding(Theme.Padding);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 18,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // section: watched targets
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // targets label
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45F));   // targets box
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // include defaults
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // section: current state
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // states label
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55F));   // states list
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // section: checks and notifications
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // interval
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // notifications
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // route changes
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // cooldown
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // section: history and startup
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // history retention
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // startup
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // section: appearance
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // theme
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // buttons

        AddSpanning(layout, Theme.CreateSectionLabel("Sledované ciele", new Padding(3, 0, 3, Theme.SmallGap + 1)), 0);
        AddSpanning(layout, Theme.CreateFieldLabel(
            "Vlastné domény / IP adresy, každá na novom riadku:", new Padding(3, 0, 3, Theme.Gap - 2)), 1);

        _targetsTextBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = Theme.MonoFont,
            Text = string.Join(Environment.NewLine, config.WatchedTargets),
        };
        AddSpanning(layout, Theme.Frame(_targetsTextBox), 2);

        _defaultsCheckBox = new CheckBox
        {
            Text = $"Sledovať aj predvolené ciele aplikácie ({AppConfig.DefaultTargets.Count})",
            Checked = config.IncludeDefaultTargets != false,
            AutoSize = true,
            Margin = new Padding(3, 6, 3, 3),
        };
        Theme.StyleToolTip(new ToolTip(components))
            .SetToolTip(_defaultsCheckBox, string.Join(Environment.NewLine, AppConfig.DefaultTargets));
        _defaultsCheckBox.CheckedChanged += (_, _) => RefreshTargetStates();
        AddSpanning(layout, _defaultsCheckBox, 3);

        AddSpanning(layout, Theme.CreateSectionLabel("Aktuálny stav cieľov"), 4);
        _statesLabel = Theme.CreateFieldLabel(string.Empty, new Padding(3, 0, 3, Theme.Gap - 2));
        AddSpanning(layout, _statesLabel, 5);

        _statesListView = new ThemedListView
        {
            Dock = DockStyle.Fill,
            MultiSelect = false,
            ShowItemToolTips = true,
            AccentColumn = StateColumn,
        };
        _statesListView.Columns.Add("Cieľ", 170);
        _statesListView.Columns.Add("Aktuálny stav", 180);
        _statesListView.Columns.Add("Spojenia", 65, HorizontalAlignment.Right);
        _statesListView.Columns.Add("Posledná zmena trasy", 170);
        _statesListView.Columns.Add("Zdroj", 80);
        AddSpanning(layout, Theme.Frame(_statesListView), 6);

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

        AddSpanning(layout, Theme.CreateSectionLabel("Kontrola a upozornenia"), 7);
        layout.Controls.Add(CreateRowLabel("Interval kontroly (sekundy):"), 0, 8);
        _intervalUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinCheckIntervalSeconds,
            Maximum = AppConfig.MaxCheckIntervalSeconds,
            Value = Math.Clamp(config.CheckIntervalSeconds, AppConfig.MinCheckIntervalSeconds, AppConfig.MaxCheckIntervalSeconds),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_intervalUpDown, 1, 8);

        _notificationsCheckBox = new CheckBox
        {
            Text = "Zobrazovať upozornenia",
            Checked = config.ShowNotifications,
            AutoSize = true,
            Margin = new Padding(3, 8, 3, 3),
        };
        AddSpanning(layout, _notificationsCheckBox, 9);

        _routeChangesCheckBox = new CheckBox
        {
            Text = "Upozorniť aj na zmenu trasy cieľa (cez tunel / mimo / neurčené)",
            Checked = config.NotifyRouteChanges,
            AutoSize = true,
            Margin = new Padding(23, 3, 3, 3),
        };
        AddSpanning(layout, _routeChangesCheckBox, 10);

        layout.Controls.Add(CreateRowLabel("Pauza medzi upozorneniami na spojenie (minúty):"), 0, 11);
        _cooldownUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinCooldownMinutes,
            Maximum = AppConfig.MaxCooldownMinutes,
            Value = Math.Clamp(config.NotificationCooldownMinutes, AppConfig.MinCooldownMinutes, AppConfig.MaxCooldownMinutes),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_cooldownUpDown, 1, 11);

        AddSpanning(layout, Theme.CreateSectionLabel("História a spustenie"), 12);
        layout.Controls.Add(CreateRowLabel("Uchovať históriu detekcií (dni, 0 = vypnuté):"), 0, 13);
        _historyUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinHistoryRetentionDays,
            Maximum = AppConfig.MaxHistoryRetentionDays,
            Value = Math.Clamp(config.HistoryRetentionDays, AppConfig.MinHistoryRetentionDays, AppConfig.MaxHistoryRetentionDays),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_historyUpDown, 1, 13);

        _startupCheckBox = new CheckBox
        {
            Text = "Spustiť po štarte Windows",
            Checked = startWithWindows,
            AutoSize = true,
            Margin = new Padding(3, 8, 3, 3),
        };
        AddSpanning(layout, _startupCheckBox, 14);

        AddSpanning(layout, Theme.CreateSectionLabel("Vzhľad"), 15);
        layout.Controls.Add(CreateRowLabel("Téma:"), 0, 16);
        _themeCombo = new ThemedComboBox
        {
            Width = 200,
            Anchor = AnchorStyles.Left,
        };
        _themeCombo.Items.AddRange(ThemeChoices.Select(c => (object)c.Text).ToArray());
        _themeCombo.SelectedIndex = Math.Max(0, Array.FindIndex(ThemeChoices, c => c.Theme == config.Theme));
        // Preview: the whole app (this dialog, open windows, widget) switches at once; Zrušiť goes back.
        _themeCombo.SelectedIndexChanged += (_, _) => Theme.SetMode(SelectedTheme);
        Theme.StyleToolTip(new ToolTip(components)).SetToolTip(_themeCombo,
            "Podľa systému: sleduje nastavenie Windows „Režim aplikácií“ (svetlý / tmavý) aj jeho zmenu za behu.");
        layout.Controls.Add(_themeCombo, 1, 16);

        var okButton = new Button { Text = "Uložiť", DialogResult = DialogResult.OK, AutoSize = true };
        var cancelButton = new Button { Text = "Zrušiť", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, Theme.Padding, 0, 0),
        };
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(okButton);
        AddSpanning(layout, buttons, 17);

        _notificationsCheckBox.CheckedChanged += (_, _) => UpdateNotificationControls();
        UpdateNotificationControls();

        AcceptButton = okButton;
        CancelButton = cancelButton;
        Controls.Add(layout);
        Theme.Apply(this);
        Theme.Follow(this, RefreshTargetStates);
        FormClosed += (_, _) =>
        {
            if (DialogResult != DialogResult.OK)
            {
                Theme.SetMode(_original.Theme);   // undo the preview
            }
        };
        RefreshTargetStates();
    }

    private AppTheme SelectedTheme =>
        _themeCombo.SelectedIndex is >= 0 and var i && i < ThemeChoices.Length ? ThemeChoices[i].Theme : AppTheme.System;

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
            result.Theme = SelectedTheme;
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
            $"Posledná kontrola {time}; zmena trasy platí po {TargetRouteTracker.ConfirmationChecks} kontrolách.";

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
            item.ForeColor = Theme.Current.DisabledForeground;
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
        _statesListView.SetAccent(item, Theme.Current.RouteColor(state.Confirmed));
        return item;
    }

    /// <summary>"predvolený" for a built-in target that is included, otherwise "vlastný".</summary>
    private string SourceText(string target) =>
        _defaultsCheckBox.Checked && AppConfig.DefaultTargets.Any(d =>
            string.Equals(ZscalerDetectorService.NormalizeTarget(d), target, StringComparison.OrdinalIgnoreCase))
            ? "predvolený"
            : "vlastný";

    private void UpdateNotificationControls()
    {
        _routeChangesCheckBox.Enabled = _notificationsCheckBox.Checked;
        _cooldownUpDown.Enabled = _notificationsCheckBox.Checked;
    }

    private static void AddSpanning(TableLayoutPanel layout, Control control, int row)
    {
        layout.Controls.Add(control, 0, row);
        layout.SetColumnSpan(control, 2);
    }

    private static Label CreateRowLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 8, 10, 3),
    };
}
