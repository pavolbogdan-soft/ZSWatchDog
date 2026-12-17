namespace ZSWatchDog.Models;

/// <summary>Which path traffic to a watched target takes relative to the Zscaler tunnel.</summary>
public enum TargetRoute
{
    /// <summary>Connections (or the route) to the target use the Zscaler virtual adapter.</summary>
    ThroughTunnel,

    /// <summary>Connections (or the route) to the target bypass Zscaler.</summary>
    OutsideTunnel,

    /// <summary>
    /// The path cannot be told reliably, e.g. Zscaler runs without a virtual adapter
    /// (filter driver or PAC proxy), DNS failed, or the connections are mixed.
    /// </summary>
    Undetermined,

    /// <summary>
    /// The Zscaler filter driver (Z-Tunnel 2.0) handed the connections to ZSATunnel, so Zscaler sees them on this
    /// computer; whether ZSATunnel then sends them into the cloud tunnel or lets them out directly (bypass) cannot
    /// be observed. Appended last so stored values of the other members keep their meaning.
    /// </summary>
    Intercepted,
}

/// <summary>Slovak labels for <see cref="TargetRoute"/> used in the UI and notifications.</summary>
public static class TargetRouteText
{
    public static string ToDisplayText(this TargetRoute route) => route switch
    {
        TargetRoute.ThroughTunnel => "cez tunel",
        TargetRoute.OutsideTunnel => "mimo tunela",
        TargetRoute.Intercepted => "zachytené Zscalerom",
        _ => "neurčené",
    };
}
