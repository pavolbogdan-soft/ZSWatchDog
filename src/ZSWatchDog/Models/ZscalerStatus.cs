namespace ZSWatchDog.Models;

/// <summary>Traffic-light state of Zscaler on this machine.</summary>
public enum ZscalerStatus
{
    /// <summary>Zscaler is not running; no tunnel adapter and no Zscaler proxy.</summary>
    Green,

    /// <summary>Tunnel is not up, but Zscaler processes or a proxy/PAC configuration are active.</summary>
    Yellow,

    /// <summary>ZSATunnel is running or a Zscaler network adapter is up: all traffic goes through Zscaler.</summary>
    Red,
}
