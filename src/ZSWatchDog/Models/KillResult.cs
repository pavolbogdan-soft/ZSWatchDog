namespace ZSWatchDog.Models;

/// <summary>Outcome of the Kill Switch.</summary>
public enum KillResult
{
    /// <summary>The elevated command ran to completion.</summary>
    Completed,

    /// <summary>The user declined the UAC prompt.</summary>
    Cancelled,

    /// <summary>The elevated command could not be started or did not finish in time.</summary>
    Failed,
}
