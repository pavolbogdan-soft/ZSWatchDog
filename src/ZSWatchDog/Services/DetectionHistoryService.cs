using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZSWatchDog.Models;

namespace ZSWatchDog.Services;

/// <summary>
/// Turns the results of the periodic checks into <see cref="DetectionHistoryEntry"/> events and keeps them
/// in %AppData%\ZSWatchDog\history.jsonl (one JSON object per line, outside the program folder and the repository).
/// Recorded: the first classification of every target after start, confirmed route changes,
/// a target getting an active connection, and changes of the Zscaler traffic-light state.
/// Only events are stored, not every check, so the file stays small.
/// All members must be called on the UI thread.
/// </summary>
internal sealed class DetectionHistoryService
{
    /// <summary>Hard cap of entries kept in memory and on disk (oldest are dropped first).</summary>
    public const int MaxEntries = 20_000;

    /// <summary>
    /// A new connection to the same target with the same route is recorded at most once in this window,
    /// so chatty sites that keep opening and closing connections do not flood the history.
    /// </summary>
    public static readonly TimeSpan ConnectionThrottle = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly List<DetectionHistoryEntry> _entries = [];
    private readonly Dictionary<string, int> _lastConnections = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (TargetRoute Route, DateTime At)> _lastConnectionLogged = new(StringComparer.OrdinalIgnoreCase);
    private ZscalerStatus? _lastZscaler;
    private int _retentionDays;

    public DetectionHistoryService(string directory, int retentionDays)
    {
        HistoryFilePath = Path.Combine(directory, "history.jsonl");
        _retentionDays = retentionDays;
        Load();
    }

    public string HistoryFilePath { get; }

    /// <summary>All stored entries, oldest first.</summary>
    public IReadOnlyList<DetectionHistoryEntry> Entries => _entries;

    /// <summary>Raised after entries were added or the history was cleared.</summary>
    public event EventHandler? Changed;

    /// <summary>When <c>false</c> (retention 0 days) nothing is recorded and the file is not touched.</summary>
    public bool Enabled => _retentionDays > 0;

    /// <summary>Applies a new retention from the settings and drops entries that are now too old.</summary>
    public void SetRetentionDays(int retentionDays)
    {
        if (retentionDays == _retentionDays)
        {
            return;
        }

        _retentionDays = retentionDays;
        if (Enabled && Prune())
        {
            Rewrite();
            OnChanged();
        }
    }

    /// <summary>Records the events of one check and appends them to the history file.</summary>
    public void Record(
        ZscalerDetectionResult status,
        TargetsSnapshot snapshot,
        IReadOnlyList<TargetObservation> baselines,
        IReadOnlyList<TargetRouteChange> changes)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(baselines);
        ArgumentNullException.ThrowIfNull(changes);

        if (!Enabled)
        {
            return;
        }

        DateTime at = snapshot.TakenAt == DateTime.MinValue ? DateTime.Now : snapshot.TakenAt;
        var added = new List<DetectionHistoryEntry>();

        if (_lastZscaler is { } previousZscaler && previousZscaler != status.Status)
        {
            added.Add(new DetectionHistoryEntry(at, DetectionHistoryKind.ZscalerStatusChange, null, null, null, 0,
                status.Status, previousZscaler, NoteOrNull(string.Join(", ", status.Reasons))));
        }

        _lastZscaler = status.Status;

        var baselineTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TargetObservation target in baselines)
        {
            baselineTargets.Add(target.Target);
            added.Add(new DetectionHistoryEntry(at, DetectionHistoryKind.Baseline, target.Target, target.Route, null,
                target.ConnectionCount, status.Status, Note: NoteOrNull(target.Note)));
            if (target.ConnectionCount > 0)
            {
                _lastConnectionLogged[target.Target] = (target.Route, at);
            }
        }

        var changedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TargetRouteChange change in changes)
        {
            changedTargets.Add(change.Target);
            added.Add(new DetectionHistoryEntry(change.At, DetectionHistoryKind.RouteChange, change.Target, change.To,
                change.From, change.ConnectionCount, status.Status, Note: NoteOrNull(change.Note)));
            if (change.ConnectionCount > 0)
            {
                _lastConnectionLogged[change.Target] = (change.To, change.At);
            }
        }

        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TargetObservation target in snapshot.Targets)
        {
            present.Add(target.Target);
            int previousCount = _lastConnections.GetValueOrDefault(target.Target);
            _lastConnections[target.Target] = target.ConnectionCount;

            if (target.ConnectionCount == 0 || previousCount > 0 ||
                baselineTargets.Contains(target.Target) || changedTargets.Contains(target.Target))
            {
                continue;
            }

            if (_lastConnectionLogged.TryGetValue(target.Target, out var logged) &&
                logged.Route == target.Route && at - logged.At < ConnectionThrottle)
            {
                continue;
            }

            _lastConnectionLogged[target.Target] = (target.Route, at);
            added.Add(new DetectionHistoryEntry(at, DetectionHistoryKind.ConnectionStarted, target.Target, target.Route,
                null, target.ConnectionCount, status.Status, Note: NoteOrNull(target.Note)));
        }

        // Forget per-target state of targets removed from the configuration.
        foreach (string removed in _lastConnections.Keys.Where(k => !present.Contains(k)).ToList())
        {
            _lastConnections.Remove(removed);
            _lastConnectionLogged.Remove(removed);
        }

        if (added.Count == 0)
        {
            return;
        }

        _entries.AddRange(added);
        if (Prune())
        {
            Rewrite();
        }
        else
        {
            Append(added);
        }

        OnChanged();
    }

    /// <summary>Deletes all entries and the history file.</summary>
    public bool Clear()
    {
        _entries.Clear();
        OnChanged();
        try
        {
            File.Delete(HistoryFilePath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to delete history: {ex}");
            return false;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(HistoryFilePath))
            {
                return;
            }

            foreach (string line in File.ReadLines(HistoryFilePath, Utf8NoBom))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    if (JsonSerializer.Deserialize<DetectionHistoryEntry>(line, JsonOptions) is { } entry)
                    {
                        _entries.Add(entry);
                    }
                }
                catch (JsonException)
                {
                    // Skip a damaged line (e.g. power loss during a write) instead of losing the whole history.
                }
            }

            _entries.Sort((a, b) => a.At.CompareTo(b.At));
            if (Enabled && Prune())
            {
                Rewrite();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to load history: {ex}");
        }
    }

    /// <summary>Drops entries older than the retention and over <see cref="MaxEntries"/>. Returns true when any was dropped.</summary>
    private bool Prune()
    {
        int before = _entries.Count;
        DateTime cutoff = DateTime.Now.AddDays(-_retentionDays);
        _entries.RemoveAll(e => e.At < cutoff);
        if (_entries.Count > MaxEntries)
        {
            _entries.RemoveRange(0, _entries.Count - MaxEntries);
        }

        return _entries.Count != before;
    }

    private void Append(IEnumerable<DetectionHistoryEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFilePath)!);
            File.AppendAllLines(HistoryFilePath, entries.Select(Serialize), Utf8NoBom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to append history: {ex}");
        }
    }

    private void Rewrite()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFilePath)!);
            string tempPath = HistoryFilePath + ".tmp";
            File.WriteAllLines(tempPath, _entries.Select(Serialize), Utf8NoBom);
            File.Move(tempPath, HistoryFilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to rewrite history: {ex}");
        }
    }

    private static string? NoteOrNull(string? note) => string.IsNullOrWhiteSpace(note) ? null : note;

    private static string Serialize(DetectionHistoryEntry entry) => JsonSerializer.Serialize(entry, JsonOptions);

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
