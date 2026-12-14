namespace ZSWatchDog.Models;

/// <summary>What is currently known about one watched target.</summary>
/// <param name="Target">Normalized host name or IP address as configured.</param>
/// <param name="Route">Tunnel classification.</param>
/// <param name="ConnectionCount">Number of established TCP connections to the target.</param>
/// <param name="Adapters">Network adapters the connections (or the route) use.</param>
/// <param name="Addresses">Remote IPs with an active connection, or the resolved IPs when there is none.</param>
/// <param name="Note">Short explanation of how the route was determined.</param>
public sealed record TargetObservation(
    string Target,
    TargetRoute Route,
    int ConnectionCount,
    IReadOnlyList<string> Adapters,
    IReadOnlyList<string> Addresses,
    string Note);

/// <summary>Result of one passive analysis of all watched targets.</summary>
/// <param name="TakenAt">Local time of the analysis.</param>
/// <param name="ZscalerAdapter">Name of the active Zscaler virtual adapter, if any.</param>
/// <param name="Targets">One entry per watched target.</param>
public sealed record TargetsSnapshot(
    DateTime TakenAt,
    string? ZscalerAdapter,
    IReadOnlyList<TargetObservation> Targets)
{
    public static TargetsSnapshot Empty { get; } = new(DateTime.MinValue, null, []);

    public int Count(TargetRoute route) => Targets.Count(t => t.Route == route);

    /// <summary>Targets that have an active connection and are not known to bypass Zscaler.</summary>
    public IReadOnlyList<string> ActiveNotOutside() =>
        Targets
            .Where(t => t.ConnectionCount > 0 && t.Route != TargetRoute.OutsideTunnel)
            .Select(t => t.Target)
            .ToList();
}
