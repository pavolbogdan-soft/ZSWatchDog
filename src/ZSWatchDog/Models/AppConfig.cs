namespace ZSWatchDog.Models;

/// <summary>
/// User configuration persisted to %AppData%\ZSWatchDog\config.json.
/// </summary>
public sealed class AppConfig
{
    public const int MinCheckIntervalSeconds = 1;
    public const int MaxCheckIntervalSeconds = 3600;
    public const int MinCooldownMinutes = 0;
    public const int MaxCooldownMinutes = 1440;
    public const int MinHistoryRetentionDays = 0;
    public const int MaxHistoryRetentionDays = 365;

    /// <summary>How often the Zscaler state is evaluated.</summary>
    public int CheckIntervalSeconds { get; set; } = 3;

    /// <summary>Show balloon notifications when a watched target is reached through Zscaler.</summary>
    public bool ShowNotifications { get; set; } = true;

    /// <summary>
    /// Also notify when a watched target changes its route (through tunnel / outside / undetermined).
    /// These notifications are not subject to the cooldown; each change is reported once.
    /// </summary>
    public bool NotifyRouteChanges { get; set; } = true;

    /// <summary>Minimum delay between two "active connection" balloon notifications.</summary>
    public int NotificationCooldownMinutes { get; set; } = 5;

    /// <summary>
    /// How many days the detection history (%AppData%\ZSWatchDog\history.jsonl) is kept.
    /// 0 turns the history off (nothing is recorded, existing entries stay until cleared).
    /// </summary>
    public int HistoryRetentionDays { get; set; } = 30;

    /// <summary>Domains, subdomains or IPv4/IPv6 addresses to watch for active TCP connections.</summary>
    public List<string> WatchedTargets { get; set; } =
    [
        "github.com",
        "chatgpt.com",
        "gemini.google.com",
        "192.168.1.1",
    ];

    /// <summary>Clamps values loaded from disk into sane ranges.</summary>
    public void Normalize()
    {
        CheckIntervalSeconds = Math.Clamp(CheckIntervalSeconds, MinCheckIntervalSeconds, MaxCheckIntervalSeconds);
        NotificationCooldownMinutes = Math.Clamp(NotificationCooldownMinutes, MinCooldownMinutes, MaxCooldownMinutes);
        HistoryRetentionDays = Math.Clamp(HistoryRetentionDays, MinHistoryRetentionDays, MaxHistoryRetentionDays);
        WatchedTargets = (WatchedTargets ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public AppConfig Clone() => new()
    {
        CheckIntervalSeconds = CheckIntervalSeconds,
        ShowNotifications = ShowNotifications,
        NotifyRouteChanges = NotifyRouteChanges,
        NotificationCooldownMinutes = NotificationCooldownMinutes,
        HistoryRetentionDays = HistoryRetentionDays,
        WatchedTargets = [.. WatchedTargets],
    };
}
