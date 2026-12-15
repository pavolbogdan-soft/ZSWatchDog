using System.Text.Json.Serialization;

namespace ZSWatchDog.Models;

/// <summary>Kind of event stored in the detection history.</summary>
public enum DetectionHistoryKind
{
    /// <summary>First classification of a target after start or after it was added to the watch list.</summary>
    Baseline,

    /// <summary>A confirmed change of the target's route (see <see cref="Services.TargetRouteTracker"/>).</summary>
    RouteChange,

    /// <summary>The target got an active TCP connection after having none.</summary>
    ConnectionStarted,

    /// <summary>The overall Zscaler traffic-light state changed (no target).</summary>
    ZscalerStatusChange,
}

/// <summary>One line of the detection history (stored as JSON Lines in %AppData%\ZSWatchDog\history.jsonl).</summary>
/// <param name="At">Local time of the check that produced the event.</param>
/// <param name="Kind">What happened.</param>
/// <param name="Target">Normalized host name or IP address; <c>null</c> for <see cref="DetectionHistoryKind.ZscalerStatusChange"/>.</param>
/// <param name="Route">Route of the target at that time; <c>null</c> for Zscaler state changes.</param>
/// <param name="PreviousRoute">Previous confirmed route, only for <see cref="DetectionHistoryKind.RouteChange"/>.</param>
/// <param name="ConnectionCount">Established TCP connections to the target at that time.</param>
/// <param name="Zscaler">Zscaler traffic-light state at that time.</param>
/// <param name="PreviousZscaler">Previous Zscaler state, only for <see cref="DetectionHistoryKind.ZscalerStatusChange"/>.</param>
/// <param name="Note">
/// Why the target got its route (<see cref="TargetObservation.Note"/>), or the Zscaler indicators for a state change.
/// <c>null</c> in entries written before version 1.7.0.
/// </param>
public sealed record DetectionHistoryEntry(
    DateTime At,
    DetectionHistoryKind Kind,
    string? Target,
    TargetRoute? Route,
    TargetRoute? PreviousRoute,
    int ConnectionCount,
    ZscalerStatus Zscaler,
    ZscalerStatus? PreviousZscaler = null,
    string? Note = null)
{
    /// <summary>Slovak description of the event for the history window.</summary>
    [JsonIgnore]
    public string EventText => Kind switch
    {
        DetectionHistoryKind.Baseline => "východiskový stav",
        DetectionHistoryKind.RouteChange => "zmena trasy",
        DetectionHistoryKind.ConnectionStarted => "nové spojenie",
        DetectionHistoryKind.ZscalerStatusChange => "zmena stavu Zscaleru",
        _ => Kind.ToString(),
    };

    /// <summary>Route column text, e.g. "mimo tunela → cez tunel".</summary>
    [JsonIgnore]
    public string RouteText => Kind switch
    {
        DetectionHistoryKind.ZscalerStatusChange => "–",
        DetectionHistoryKind.RouteChange when PreviousRoute is { } from && Route is { } to =>
            $"{from.ToDisplayText()} → {to.ToDisplayText()}",
        _ => Route?.ToDisplayText() ?? "–",
    };

    /// <summary>Zscaler column text, e.g. "zelená → červená".</summary>
    [JsonIgnore]
    public string ZscalerText => PreviousZscaler is { } previous
        ? $"{ZscalerStatusText.ToShortText(previous)} → {ZscalerStatusText.ToShortText(Zscaler)}"
        : ZscalerStatusText.ToShortText(Zscaler);
}

/// <summary>Short Slovak labels for <see cref="ZscalerStatus"/>.</summary>
public static class ZscalerStatusText
{
    public static string ToShortText(this ZscalerStatus status) => status switch
    {
        ZscalerStatus.Red => "červená",
        ZscalerStatus.Yellow => "žltá",
        _ => "zelená",
    };
}
