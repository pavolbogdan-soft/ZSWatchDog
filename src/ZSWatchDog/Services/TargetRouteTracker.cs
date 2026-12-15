using ZSWatchDog.Models;

namespace ZSWatchDog.Services;

/// <summary>
/// Remembers the last confirmed route of every watched target and reports when it changes
/// (through tunnel / outside / undetermined). A new route must be seen in
/// <see cref="ConfirmationChecks"/> consecutive snapshots before it counts, so a single
/// flapping check (DNS hiccup, connection closing) does not raise a notification.
/// The first snapshot of a target only sets the baseline.
/// </summary>
internal sealed class TargetRouteTracker
{
    /// <summary>How many consecutive checks must agree on a new route.</summary>
    public const int ConfirmationChecks = 2;

    private readonly Dictionary<string, TargetRoute> _confirmed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (TargetRoute Route, int Seen)> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TargetRouteChange> _lastChanges = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TargetObservation> _lastBaselines = [];

    /// <summary>Most recent confirmed change per target (only targets that changed since start).</summary>
    public IReadOnlyDictionary<string, TargetRouteChange> LastChanges => _lastChanges;

    /// <summary>Targets whose baseline was set by the last <see cref="Update"/> (first seen since start or re-added).</summary>
    public IReadOnlyList<TargetObservation> LastBaselines => _lastBaselines;

    /// <summary>
    /// Returns the confirmed route of a target (and a route waiting for confirmation, if any),
    /// or <c>null</c> when the target has not been checked since start or since it was added.
    /// </summary>
    /// <param name="target">Normalized host name or IP address.</param>
    public TargetRouteState? GetState(string target)
    {
        if (string.IsNullOrEmpty(target) || !_confirmed.TryGetValue(target, out TargetRoute confirmed))
        {
            return null;
        }

        TargetRoute? pending = _pending.TryGetValue(target, out var waiting) ? waiting.Route : null;
        return new TargetRouteState(target, confirmed, pending);
    }

    /// <summary>Feeds a new snapshot and returns the route changes it confirmed.</summary>
    public IReadOnlyList<TargetRouteChange> Update(TargetsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var changes = new List<TargetRouteChange>();
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _lastBaselines.Clear();

        foreach (TargetObservation target in snapshot.Targets)
        {
            present.Add(target.Target);

            if (!_confirmed.TryGetValue(target.Target, out TargetRoute previous))
            {
                _confirmed[target.Target] = target.Route;
                _lastBaselines.Add(target);
                continue;
            }

            if (previous == target.Route)
            {
                _pending.Remove(target.Target);
                continue;
            }

            int seen = _pending.TryGetValue(target.Target, out var pending) && pending.Route == target.Route
                ? pending.Seen + 1
                : 1;
            if (seen < ConfirmationChecks)
            {
                _pending[target.Target] = (target.Route, seen);
                continue;
            }

            _pending.Remove(target.Target);
            _confirmed[target.Target] = target.Route;
            var change = new TargetRouteChange(target.Target, previous, target.Route, target.ConnectionCount, snapshot.TakenAt, target.Note);
            _lastChanges[target.Target] = change;
            changes.Add(change);
        }

        // Forget targets removed from the configuration; re-adding one starts a fresh baseline.
        foreach (string removed in _confirmed.Keys.Where(k => !present.Contains(k)).ToList())
        {
            _confirmed.Remove(removed);
            _pending.Remove(removed);
            _lastChanges.Remove(removed);
        }

        return changes;
    }
}
