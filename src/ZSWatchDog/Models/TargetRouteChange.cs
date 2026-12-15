namespace ZSWatchDog.Models;

/// <summary>A confirmed change of a watched target's tunnel classification.</summary>
/// <param name="Target">Normalized host name or IP address.</param>
/// <param name="From">Previous confirmed route.</param>
/// <param name="To">New confirmed route.</param>
/// <param name="ConnectionCount">Established TCP connections to the target when the change was confirmed.</param>
/// <param name="At">Local time the change was confirmed.</param>
/// <param name="Note">Why the target got the new route (<see cref="TargetObservation.Note"/>).</param>
public sealed record TargetRouteChange(
    string Target,
    TargetRoute From,
    TargetRoute To,
    int ConnectionCount,
    DateTime At,
    string Note = "")
{
    /// <summary>Short text such as "mimo tunela → cez tunel".</summary>
    public string Transition => $"{From.ToDisplayText()} → {To.ToDisplayText()}";
}
