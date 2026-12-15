using ZSWatchDog.Models;

namespace ZSWatchDog.UI;

/// <summary>Settings dialog: watched domains/IPs, check interval, notifications and autostart.</summary>
internal sealed class SettingsForm : Form
{
    private readonly TextBox _targetsTextBox;
    private readonly NumericUpDown _intervalUpDown;
    private readonly CheckBox _notificationsCheckBox;
    private readonly CheckBox _routeChangesCheckBox;
    private readonly NumericUpDown _cooldownUpDown;
    private readonly NumericUpDown _historyUpDown;
    private readonly CheckBox _startupCheckBox;
    private readonly AppConfig _original;
    private readonly Font _monospaceFont = new(FontFamily.GenericMonospace, 9.5F);

    public SettingsForm(AppConfig config, bool startWithWindows)
    {
        ArgumentNullException.ThrowIfNull(config);
        _original = config.Clone();

        Text = "ZSWatchDog – nastavenia";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(460, 540);
        MinimumSize = new Size(400, 450);
        Padding = new Padding(10);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 9,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // targets label
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // targets box
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // interval
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // notifications
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // route changes
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // cooldown
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // history retention
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // startup
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // buttons

        var targetsLabel = new Label
        {
            Text = "Sledované domény / IP adresy (každá na novom riadku):",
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

        layout.Controls.Add(CreateRowLabel("Interval kontroly (sekundy):"), 0, 2);
        _intervalUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinCheckIntervalSeconds,
            Maximum = AppConfig.MaxCheckIntervalSeconds,
            Value = Math.Clamp(config.CheckIntervalSeconds, AppConfig.MinCheckIntervalSeconds, AppConfig.MaxCheckIntervalSeconds),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_intervalUpDown, 1, 2);

        _notificationsCheckBox = new CheckBox
        {
            Text = "Zobrazovať upozornenia",
            Checked = config.ShowNotifications,
            AutoSize = true,
            Margin = new Padding(3, 8, 3, 3),
        };
        layout.Controls.Add(_notificationsCheckBox, 0, 3);
        layout.SetColumnSpan(_notificationsCheckBox, 2);

        _routeChangesCheckBox = new CheckBox
        {
            Text = "Upozorniť aj na zmenu trasy cieľa (cez tunel / mimo / neurčené)",
            Checked = config.NotifyRouteChanges,
            AutoSize = true,
            Margin = new Padding(23, 3, 3, 3),
        };
        layout.Controls.Add(_routeChangesCheckBox, 0, 4);
        layout.SetColumnSpan(_routeChangesCheckBox, 2);

        layout.Controls.Add(CreateRowLabel("Pauza medzi upozorneniami na spojenie (minúty):"), 0, 5);
        _cooldownUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinCooldownMinutes,
            Maximum = AppConfig.MaxCooldownMinutes,
            Value = Math.Clamp(config.NotificationCooldownMinutes, AppConfig.MinCooldownMinutes, AppConfig.MaxCooldownMinutes),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_cooldownUpDown, 1, 5);

        layout.Controls.Add(CreateRowLabel("Uchovať históriu detekcií (dni, 0 = vypnuté):"), 0, 6);
        _historyUpDown = new NumericUpDown
        {
            Minimum = AppConfig.MinHistoryRetentionDays,
            Maximum = AppConfig.MaxHistoryRetentionDays,
            Value = Math.Clamp(config.HistoryRetentionDays, AppConfig.MinHistoryRetentionDays, AppConfig.MaxHistoryRetentionDays),
            Width = 90,
            Anchor = AnchorStyles.Left,
        };
        layout.Controls.Add(_historyUpDown, 1, 6);

        _startupCheckBox = new CheckBox
        {
            Text = "Spustiť po štarte Windows",
            Checked = startWithWindows,
            AutoSize = true,
            Margin = new Padding(3, 8, 3, 3),
        };
        layout.Controls.Add(_startupCheckBox, 0, 7);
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
        layout.Controls.Add(buttons, 0, 8);
        layout.SetColumnSpan(buttons, 2);

        _notificationsCheckBox.CheckedChanged += (_, _) => UpdateNotificationControls();
        UpdateNotificationControls();

        AcceptButton = okButton;
        CancelButton = cancelButton;
        Controls.Add(layout);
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
            _monospaceFont.Dispose();
        }
    }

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
