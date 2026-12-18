using System.Text.Json.Serialization;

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

    /// <summary>
    /// Targets built into the application. They are not stored in config.json; whether they are watched is
    /// controlled by <see cref="IncludeDefaultTargets"/>, so a new version can extend the list for everybody.
    /// </summary>
    public static IReadOnlyList<string> DefaultTargets { get; } =
    [
        "github.com",
        "chatgpt.com",
        "gemini.google.com",
        "claude.ai",
        "api.anthropic.com",
        "youtube.com",
        "facebook.com",
        "instagram.com",
        "web.whatsapp.com",
        "messenger.com",
        "viber.com",
        "slack.com",
        "app.slack.com",
        "chat.google.com",
        "messages.google.com",
        "192.168.1.1",
    ];

    /// <summary>
    /// Also watch <see cref="DefaultTargets"/>. <c>null</c> only in config files written before version 1.7.0,
    /// which are migrated by <see cref="Normalize"/>.
    /// </summary>
    public bool? IncludeDefaultTargets { get; set; }

    /// <summary>
    /// User-defined domains, subdomains or IPv4/IPv6 addresses to watch for active TCP connections,
    /// in addition to <see cref="DefaultTargets"/> when <see cref="IncludeDefaultTargets"/> is on.
    /// </summary>
    public List<string> WatchedTargets { get; set; } = [];

    /// <summary>Colour theme of the windows: follow Windows (default), dark or light.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Show the small always-on-top status widget (toggled from the tray menu).</summary>
    public bool ShowFloatingWidget { get; set; }

    /// <summary>Show the floating widget as a compact horizontal strip of target badges instead of the list.</summary>
    public bool FloatingWidgetCompact { get; set; }

    /// <summary>The compact strip runs vertically (it was docked to the left or right screen edge).</summary>
    public bool FloatingWidgetVertical { get; set; }

    /// <summary>
    /// Last screen position (top-left corner, in pixels) of the floating widget; <c>null</c> until it was moved.
    /// A position outside all current screens is ignored and the widget goes to the bottom-right corner.
    /// </summary>
    public int? FloatingWidgetX { get; set; }

    /// <inheritdoc cref="FloatingWidgetX"/>
    public int? FloatingWidgetY { get; set; }

    /// <summary>The targets actually watched: defaults (if included) followed by the user's own, without duplicates.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> EffectiveTargets => CombineTargets(IncludeDefaultTargets != false, WatchedTargets);

    /// <summary>Defaults (if <paramref name="includeDefaults"/>) followed by <paramref name="userTargets"/>, without duplicates.</summary>
    public static List<string> CombineTargets(bool includeDefaults, IEnumerable<string> userTargets) =>
        (includeDefaults ? DefaultTargets : [])
        .Concat(userTargets)
        .Where(t => !string.IsNullOrWhiteSpace(t))
        .Select(t => t.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Clamps values loaded from disk into sane ranges.</summary>
    public void Normalize()
    {
        CheckIntervalSeconds = Math.Clamp(CheckIntervalSeconds, MinCheckIntervalSeconds, MaxCheckIntervalSeconds);
        NotificationCooldownMinutes = Math.Clamp(NotificationCooldownMinutes, MinCooldownMinutes, MaxCooldownMinutes);
        HistoryRetentionDays = Math.Clamp(HistoryRetentionDays, MinHistoryRetentionDays, MaxHistoryRetentionDays);
        if (!Enum.IsDefined(Theme))
        {
            Theme = AppTheme.System;
        }

        WatchedTargets = (WatchedTargets ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Before 1.7.0 the defaults were copied into WatchedTargets. Keep only the user's own entries there
        // and turn the built-in list on, so the watched set stays the same and gains new defaults.
        if (IncludeDefaultTargets is null)
        {
            IncludeDefaultTargets = true;
            WatchedTargets.RemoveAll(t => DefaultTargets.Contains(t, StringComparer.OrdinalIgnoreCase));
        }
    }

    public AppConfig Clone() => new()
    {
        CheckIntervalSeconds = CheckIntervalSeconds,
        ShowNotifications = ShowNotifications,
        NotifyRouteChanges = NotifyRouteChanges,
        NotificationCooldownMinutes = NotificationCooldownMinutes,
        HistoryRetentionDays = HistoryRetentionDays,
        IncludeDefaultTargets = IncludeDefaultTargets,
        WatchedTargets = [.. WatchedTargets],
        Theme = Theme,
        ShowFloatingWidget = ShowFloatingWidget,
        FloatingWidgetCompact = FloatingWidgetCompact,
        FloatingWidgetVertical = FloatingWidgetVertical,
        FloatingWidgetX = FloatingWidgetX,
        FloatingWidgetY = FloatingWidgetY,
    };
}
