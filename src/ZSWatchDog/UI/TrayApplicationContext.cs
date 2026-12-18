using System.Diagnostics;
using ZSWatchDog.Models;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Windowless application context: owns the tray icon, its context menu and the periodic check.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private const int MaxTooltipLength = 63;   // NOTIFYICONDATA.szTip limit used by older Windows APIs
    private const int MaxBalloonTextLength = 255;
    private const string AppName = "ZSWatchDog";
    private const int MaxListedRouteChanges = 4;

    private readonly ConfigService _configService = new();
    private readonly StartupService _startupService = new();
    private readonly ZscalerDetectorService _detector = new();
    private readonly TargetRouteTracker _routeTracker = new();
    private readonly DetectionHistoryService _history;

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _targetsSummaryItem;
    private readonly ToolStripMenuItem _killItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _widgetItem;
    private readonly System.Windows.Forms.Timer _timer;

    private AppConfig _config;
    private StatusIcon? _currentIcon;
    private ZscalerStatus? _currentStatus;
    private DateTime _lastNotificationUtc = DateTime.MinValue;
    private bool _checkInProgress;
    private bool _killInProgress;
    private bool _disposed;
    private SettingsForm? _settingsForm;
    private TargetsOverviewForm? _overviewForm;
    private DetectionHistoryForm? _historyForm;
    private FloatingWidgetForm? _widgetForm;
    private ZscalerDetectionResult? _lastResult;
    private TargetsSnapshot _lastSnapshot = TargetsSnapshot.Empty;
    private BalloonAction _balloonAction = BalloonAction.None;

    /// <summary>What a click on the currently shown balloon does.</summary>
    private enum BalloonAction
    {
        None,
        KillSwitch,
        ShowOverview,
    }

    public TrayApplicationContext()
    {
        _config = _configService.Load();
        Theme.SetMode(_config.Theme);
        _history = new DetectionHistoryService(_configService.ConfigDirectory, _config.HistoryRetentionDays);

        _statusItem = new ToolStripMenuItem("Zisťujem stav…") { Enabled = false };
        _targetsSummaryItem = new ToolStripMenuItem("Ciele: zisťujem…") { Enabled = false };
        var overviewItem = new ToolStripMenuItem("Prehľad cieľov (cez tunel / mimo)...", null, (_, _) => ShowOverview());
        var historyItem = new ToolStripMenuItem("História detekcií...", null, (_, _) => ShowHistory(null));
        _widgetItem = new ToolStripMenuItem("Plávajúci widget", null, (_, _) => SetWidgetVisible(!_config.ShowFloatingWidget, save: true))
        {
            ToolTipText = "Malé okno vždy navrchu so stavom Zscaleru a cieľov (podrobnosti po prejdení myšou).",
        };
        _killItem = new ToolStripMenuItem("Ukončiť Zscaler (Kill Switch)", null, (_, _) => ConfirmAndKillZscaler());
        var settingsItem = new ToolStripMenuItem("Nastavenia a zoznam domén...", null, (_, _) => ShowSettings());
        _startupItem = new ToolStripMenuItem("Spustiť po štarte Windows", null, (_, _) => ToggleStartup());
        var exitItem = new ToolStripMenuItem("Ukončiť ZSWatchDog", null, (_, _) => ExitApplication());

        _menu = new ContextMenuStrip();
        Theme.StyleMenu(_menu);
        _menu.Items.AddRange(
        [
            _statusItem,
            _targetsSummaryItem,
            overviewItem,
            historyItem,
            _widgetItem,
            new ToolStripSeparator(),
            _killItem,
            settingsItem,
            _startupItem,
            new ToolStripSeparator(),
            exitItem,
        ]);
        _menu.Opening += (_, _) =>
        {
            _startupItem.Checked = _startupService.IsEnabled();
            _widgetItem.Checked = _config.ShowFloatingWidget;
        };

        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Text = AppName,
        };
        _notifyIcon.BalloonTipClicked += (_, _) => OnBalloonClicked();
        _notifyIcon.DoubleClick += (_, _) => ShowSettings();

        ApplyStatusIcon(ZscalerStatus.Green);
        _notifyIcon.Visible = true;

        _timer = new System.Windows.Forms.Timer { Interval = IntervalMilliseconds(_config) };
        _timer.Tick += async (_, _) => await RunCheckAsync();
        _timer.Start();

        if (_config.ShowFloatingWidget)
        {
            SetWidgetVisible(true, save: false);
        }

        _ = RunCheckAsync();
    }

    private static int IntervalMilliseconds(AppConfig config) =>
        Math.Clamp(config.CheckIntervalSeconds, AppConfig.MinCheckIntervalSeconds, AppConfig.MaxCheckIntervalSeconds) * 1000;

    /// <summary>
    /// Runs detection on a worker thread (process/adapter enumeration and DNS can block)
    /// and applies the result back on the UI thread.
    /// </summary>
    private async Task RunCheckAsync()
    {
        if (_checkInProgress || _disposed)
        {
            return;
        }

        _checkInProgress = true;
        try
        {
            AppConfig config = _config;
            List<string> targets = [.. config.EffectiveTargets];

            (ZscalerDetectionResult result, TargetsSnapshot snapshot) = await Task.Run(() =>
            {
                ZscalerDetectionResult status = _detector.DetectStatus();
                TargetsSnapshot analysis = targets.Count > 0
                    ? _detector.AnalyzeTargets(targets, status.Status)
                    : TargetsSnapshot.Empty with { TakenAt = DateTime.Now };
                return (status, analysis);
            });

            if (_disposed)
            {
                return;
            }

            // Warn only about connected targets that are not known to bypass Zscaler.
            IReadOnlyList<string> hits = result.Status != ZscalerStatus.Green ? snapshot.ActiveNotOutside() : [];

            IReadOnlyList<TargetRouteChange> changes = _routeTracker.Update(snapshot);
            RecordHistory(result, snapshot, changes);

            _lastResult = result;
            _lastSnapshot = snapshot;
            UpdateUi(result, snapshot, hits);
            if (!MaybeNotifyRouteChanges(result, changes, config))
            {
                MaybeNotify(result, snapshot, hits, config);
            }
        }
        catch (Exception ex)
        {
            // A failed check must never take the tray app down; the next tick retries.
            Debug.WriteLine($"ZSWatchDog: check failed: {ex}");
        }
        finally
        {
            _checkInProgress = false;
        }
    }

    /// <summary>Stores the events of this check; a history failure must not break the check itself.</summary>
    private void RecordHistory(ZscalerDetectionResult result, TargetsSnapshot snapshot, IReadOnlyList<TargetRouteChange> changes)
    {
        try
        {
            _history.Record(result, snapshot, _routeTracker.LastBaselines, changes);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ZSWatchDog: history recording failed: {ex}");
        }
    }

    private void UpdateUi(ZscalerDetectionResult result, TargetsSnapshot snapshot, IReadOnlyList<string> hits)
    {
        ApplyStatusIcon(result.Status);

        string statusText = result.Reasons.Count > 0
            ? $"{result.Description} ({string.Join(", ", result.Reasons)})"
            : result.Description;
        _statusItem.Text = statusText;
        _targetsSummaryItem.Text = FormatSummary(snapshot);

        string tooltip = $"{AppName}: {result.Description}";
        if (hits.Count > 0)
        {
            tooltip += $" – {string.Join(", ", hits)}";
        }

        _notifyIcon.Text = Truncate(tooltip, MaxTooltipLength);
        _killItem.Enabled = result.Status != ZscalerStatus.Green && !_killInProgress;

        if (_overviewForm is { IsDisposed: false })
        {
            _overviewForm.UpdateSnapshot(result, snapshot, _routeTracker.LastChanges);
        }

        if (_widgetForm is { IsDisposed: false })
        {
            _widgetForm.UpdateSnapshot(result, snapshot, _routeTracker.LastChanges);
        }

        // The settings dialog is modal, but the timer keeps ticking, so its state list stays live.
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.UpdateTargetStates(snapshot);
        }
    }

    /// <summary>One-line summary of the target classification, used in the tray menu and the overview.</summary>
    internal static string FormatSummary(TargetsSnapshot snapshot)
    {
        if (snapshot.Targets.Count == 0)
        {
            return "Ciele: žiadne sledované ciele";
        }

        int active = snapshot.Targets.Count(t => t.ConnectionCount > 0);
        int intercepted = snapshot.Count(TargetRoute.Intercepted);
        return $"Ciele: cez tunel {snapshot.Count(TargetRoute.ThroughTunnel)} | " +
               (intercepted > 0 ? $"zachytené {intercepted} | " : string.Empty) +
               $"mimo {snapshot.Count(TargetRoute.OutsideTunnel)} | " +
               $"neurčené {snapshot.Count(TargetRoute.Undetermined)} " +
               $"(aktívne spojenie: {active})";
    }

    private void ShowOverview()
    {
        if (_overviewForm is { IsDisposed: false })
        {
            _overviewForm.WindowState = FormWindowState.Normal;
            _overviewForm.Activate();
            return;
        }

        var form = new TargetsOverviewForm(() => _ = RunCheckAsync(), ShowHistory);
        form.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_overviewForm, form))
            {
                _overviewForm = null;
            }

            form.Dispose();
        };
        form.UpdateSnapshot(_lastResult, _lastSnapshot, _routeTracker.LastChanges);
        _overviewForm = form;
        form.Show();
        form.Activate();
        _ = RunCheckAsync();
    }

    /// <summary>Shows or hides the floating widget; with <paramref name="save"/> the choice is stored in config.json.</summary>
    private void SetWidgetVisible(bool visible, bool save)
    {
        if (save && visible != _config.ShowFloatingWidget)
        {
            UpdateConfig(c => c.ShowFloatingWidget = visible);
        }

        _widgetItem.Checked = visible;
        if (!visible)
        {
            _widgetForm?.Close();
            _widgetForm = null;
            return;
        }

        if (_widgetForm is { IsDisposed: false })
        {
            return;
        }

        var form = new FloatingWidgetForm(
            _menu,
            target =>
            {
                if (target is null)
                {
                    ShowOverview();
                }
                else
                {
                    ShowHistory(target);
                }
            },
            (location, vertical) => UpdateConfig(c =>
            {
                c.FloatingWidgetX = location.X;
                c.FloatingWidgetY = location.Y;
                c.FloatingWidgetVertical = vertical;
            }),
            _config.FloatingWidgetCompact,
            _config.FloatingWidgetVertical,
            compact => UpdateConfig(c => c.FloatingWidgetCompact = compact));
        form.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_widgetForm, form))
            {
                _widgetForm = null;
            }

            form.Dispose();
        };
        form.UpdateSnapshot(_lastResult, _lastSnapshot, _routeTracker.LastChanges);
        form.PlaceAt(_config.FloatingWidgetX is { } x && _config.FloatingWidgetY is { } y ? new Point(x, y) : null);
        _widgetForm = form;
        form.Show();
    }

    /// <summary>Changes a copy of the configuration, saves it and makes it current (UI thread only).</summary>
    private void UpdateConfig(Action<AppConfig> change)
    {
        AppConfig updated = _config.Clone();
        change(updated);
        if (!_configService.Save(updated))
        {
            Debug.WriteLine("ZSWatchDog: failed to save the widget settings.");
        }

        _config = updated;
    }

    /// <summary>Opens (or brings to front) the detection history, optionally filtered to one target.</summary>
    private void ShowHistory(string? target)
    {
        if (_historyForm is { IsDisposed: false })
        {
            if (target is not null)
            {
                _historyForm.SelectTarget(target);
            }

            _historyForm.WindowState = FormWindowState.Normal;
            _historyForm.Activate();
            return;
        }

        var form = new DetectionHistoryForm(_history, target);
        form.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_historyForm, form))
            {
                _historyForm = null;
            }

            form.Dispose();
        };
        _historyForm = form;
        form.Show();
        form.Activate();
    }

    /// <summary>Replaces the tray icon only when the state changes and frees the previous HICON.</summary>
    private void ApplyStatusIcon(ZscalerStatus status)
    {
        if (_currentStatus == status && _currentIcon is not null)
        {
            return;
        }

        StatusIcon newIcon = StatusIcon.Create(status);
        StatusIcon? oldIcon = _currentIcon;

        _notifyIcon.Icon = newIcon.Icon;
        _currentIcon = newIcon;
        _currentStatus = status;

        oldIcon?.Dispose();
    }

    /// <summary>
    /// Shows one balloon summarising the route changes confirmed by the last check.
    /// Not limited by the cooldown (every change is reported once), but it restarts the cooldown
    /// so the "active connection" balloon does not follow right after it.
    /// </summary>
    /// <returns><c>true</c> when a balloon was shown.</returns>
    private bool MaybeNotifyRouteChanges(ZscalerDetectionResult result, IReadOnlyList<TargetRouteChange> changes, AppConfig config)
    {
        if (changes.Count == 0 || !config.ShowNotifications || !config.NotifyRouteChanges)
        {
            return false;
        }

        // Moving into the tunnel (or losing certainty while Zscaler runs) is the risky direction.
        bool risky = result.Status != ZscalerStatus.Green && changes.Any(c => c.To != TargetRoute.OutsideTunnel);
        bool allOutside = changes.All(c => c.To == TargetRoute.OutsideTunnel);

        string title = changes.Count == 1
            ? $"{changes[0].Target}: {changes[0].To.ToDisplayText()}"
            : allOutside
                ? $"{changes.Count} cieľov je teraz mimo tunela"
                : $"Zmena trasy pre {changes.Count} cieľov";

        IEnumerable<string> lines = changes
            .OrderByDescending(c => c.ConnectionCount > 0)
            .ThenBy(c => c.Target, StringComparer.OrdinalIgnoreCase)
            .Take(MaxListedRouteChanges)
            .Select(FormatRouteChange);
        string text = string.Join(Environment.NewLine, lines);
        if (changes.Count > MaxListedRouteChanges)
        {
            text += Environment.NewLine + $"… a ďalšie ({changes.Count - MaxListedRouteChanges})";
        }

        text += Environment.NewLine + (risky
            ? "Kliknite sem pre ukončenie Zscaleru."
            : "Kliknite sem pre prehľad cieľov.");

        ShowBalloon(title, text, risky ? ToolTipIcon.Warning : ToolTipIcon.Info,
            risky ? BalloonAction.KillSwitch : BalloonAction.ShowOverview);
        _lastNotificationUtc = DateTime.UtcNow;
        return true;
    }

    private static string FormatRouteChange(TargetRouteChange change) =>
        change.ConnectionCount > 0
            ? $"{change.Target}: {change.Transition} (spojenia: {change.ConnectionCount})"
            : $"{change.Target}: {change.Transition}";

    private void MaybeNotify(ZscalerDetectionResult result, TargetsSnapshot snapshot, IReadOnlyList<string> hits, AppConfig config)
    {
        if (result.Status == ZscalerStatus.Green || !config.ShowNotifications || hits.Count == 0)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (now - _lastNotificationUtc < TimeSpan.FromMinutes(config.NotificationCooldownMinutes))
        {
            return;
        }

        _lastNotificationUtc = now;

        string title = result.Status == ZscalerStatus.Red
            ? "Prevádzka ide cez Zscaler tunel"
            : "Zscaler je čiastočne aktívny";
        // Name the route of every hit so "through tunnel" and "undetermined" are told apart.
        IEnumerable<string> described = hits.Select(hit =>
            snapshot.Targets.FirstOrDefault(t => string.Equals(t.Target, hit, StringComparison.OrdinalIgnoreCase)) is { } target
                ? $"{hit} ({target.Route.ToDisplayText()})"
                : hit);
        string text =
            $"Aktívne spojenie na: {string.Join(", ", described)}" + Environment.NewLine +
            "Kliknite sem pre ukončenie Zscaleru.";

        ShowBalloon(title, text, ToolTipIcon.Warning, BalloonAction.KillSwitch);
    }

    private void ShowBalloon(string title, string text, ToolTipIcon icon, BalloonAction action)
    {
        _balloonAction = action;
        _notifyIcon.ShowBalloonTip(10_000, title, Truncate(text, MaxBalloonTextLength), icon);
    }

    private void OnBalloonClicked()
    {
        BalloonAction action = _balloonAction;
        _balloonAction = BalloonAction.None;
        switch (action)
        {
            case BalloonAction.KillSwitch:
                ConfirmAndKillZscaler();
                break;
            case BalloonAction.ShowOverview:
                ShowOverview();
                break;
        }
    }

    private async void ConfirmAndKillZscaler()
    {
        // Also guards against a second confirmation dialog (menu + balloon click at the same time).
        if (_killInProgress)
        {
            return;
        }

        _killInProgress = true;
        _killItem.Enabled = false;
        try
        {
            DialogResult answer = MessageBox.Show(
                "Naozaj chcete ukončiť Zscaler?" + Environment.NewLine + Environment.NewLine +
                "Zastaví sa služba ZSAService a ukončia sa procesy ZSATray, ZSATunnel, ZSAService a ZSAUpdater. " +
                "Akcia vyžaduje oprávnenia správcu (UAC).",
                $"{AppName} – Kill Switch",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (answer != DialogResult.Yes)
            {
                return;
            }

            KillResult result = await Task.Run(_detector.KillZscaler);

            switch (result)
            {
                case KillResult.Cancelled:
                    _balloonAction = BalloonAction.None;
                    _notifyIcon.ShowBalloonTip(5_000, AppName,
                        "Ukončenie Zscaleru bolo zrušené (UAC výzva bola zamietnutá).", ToolTipIcon.Info);
                    break;
                case KillResult.Failed:
                    MessageBox.Show(
                        "Zscaler sa nepodarilo ukončiť. Skúste to znova alebo ho ukončite ručne ako správca.",
                        $"{AppName} – Kill Switch",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ZSWatchDog: Kill Switch error: {ex}");
        }
        finally
        {
            _killInProgress = false;
        }

        await RunCheckAsync();
    }

    private void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.WindowState = FormWindowState.Normal;
            _settingsForm.Activate();
            return;
        }

        using var form = new SettingsForm(_config, _startupService.IsEnabled(), _routeTracker);
        form.UpdateTargetStates(_lastSnapshot);
        _settingsForm = form;
        try
        {
            if (form.ShowDialog() != DialogResult.OK)
            {
                return;
            }

            AppConfig newConfig = form.ResultConfig;
            // The widget can be toggled or moved while the dialog is open; keep its current state.
            newConfig.ShowFloatingWidget = _config.ShowFloatingWidget;
            newConfig.FloatingWidgetCompact = _config.FloatingWidgetCompact;
            newConfig.FloatingWidgetVertical = _config.FloatingWidgetVertical;
            newConfig.FloatingWidgetX = _config.FloatingWidgetX;
            newConfig.FloatingWidgetY = _config.FloatingWidgetY;
            if (!_configService.Save(newConfig))
            {
                MessageBox.Show(
                    $"Nastavenia sa nepodarilo uložiť do súboru:{Environment.NewLine}{_configService.ConfigFilePath}",
                    AppName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }

            _config = newConfig;
            Theme.SetMode(newConfig.Theme);
            _history.SetRetentionDays(newConfig.HistoryRetentionDays);
            _timer.Interval = IntervalMilliseconds(newConfig);

            if (form.StartWithWindows != _startupService.IsEnabled())
            {
                SetStartup(form.StartWithWindows);
            }
        }
        finally
        {
            _settingsForm = null;
        }

        _ = RunCheckAsync();
    }

    private void ToggleStartup() => SetStartup(!_startupService.IsEnabled());

    private void SetStartup(bool enabled)
    {
        if (!_startupService.SetEnabled(enabled))
        {
            MessageBox.Show(
                "Nepodarilo sa zmeniť automatické spustenie po štarte Windows.",
                AppName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        _startupItem.Checked = _startupService.IsEnabled();
    }

    private void ExitApplication()
    {
        _timer.Stop();
        _overviewForm?.Close();
        _historyForm?.Close();
        _widgetForm?.Close();
        _notifyIcon.Visible = false;
        ExitThread();
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : string.Concat(text.AsSpan(0, maxLength - 1), "…");

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            Theme.StopWatchingSystem();
            _timer.Stop();
            _timer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Icon = null;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _overviewForm?.Dispose();
            _overviewForm = null;
            _historyForm?.Dispose();
            _historyForm = null;
            _widgetForm?.Dispose();
            _widgetForm = null;
            _currentIcon?.Dispose();
            _currentIcon = null;
        }

        base.Dispose(disposing);
    }
}
