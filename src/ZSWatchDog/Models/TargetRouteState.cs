namespace ZSWatchDog.Models;

/// <summary>What the route tracker currently knows about one watched target.</summary>
/// <param name="Target">Normalized host name or IP address.</param>
/// <param name="Confirmed">Last confirmed route (the baseline or the last confirmed change).</param>
/// <param name="Pending">A different route seen by the latest checks but not confirmed yet, if any.</param>
public sealed record TargetRouteState(
    string Target,
    TargetRoute Confirmed,
    TargetRoute? Pending);
