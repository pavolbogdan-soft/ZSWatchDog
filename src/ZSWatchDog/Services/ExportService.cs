using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZSWatchDog.Models;

namespace ZSWatchDog.Services;

/// <summary>File format of an export.</summary>
public enum ExportFormat
{
    /// <summary>Semicolon (or the Windows list separator) delimited text, UTF-8 with BOM so Excel reads diacritics.</summary>
    Csv,

    /// <summary>Indented JSON (UTF-8 without BOM) with machine-readable values (ISO 8601 times, enum names).</summary>
    Json,
}

/// <summary>
/// Writes the targets overview and the detection history to CSV or JSON.
/// Only writes to the file the user picked; nothing is sent anywhere.
/// </summary>
public static class ExportService
{
    private const string CsvDateFormat = "yyyy-MM-dd HH:mm:ss";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        // Keep Slovak diacritics and arrows readable instead of \uXXXX escapes; the file is not embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>UTF-8 with BOM: Excel needs the BOM to open a CSV with diacritics correctly.</summary>
    private static readonly Encoding Utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    /// <summary>JSON parsers expect no BOM (RFC 8259).</summary>
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Version of the running app, written into JSON exports.</summary>
    public static string AppVersion { get; } =
        typeof(ExportService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0]
        ?? typeof(ExportService).Assembly.GetName().Version?.ToString(3)
        ?? "?";

    /// <summary>
    /// CSV delimiter: the Windows list separator (";" for Slovak and most European locales, "," for English),
    /// which is what Excel uses when it opens a .csv by double-click.
    /// </summary>
    public static char CsvSeparator
    {
        get
        {
            string separator = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            return separator.Length == 1 && separator[0] is not ('"' or '\r' or '\n') ? separator[0] : ';';
        }
    }

    /// <summary>Format from the file extension (anything other than .json is CSV).</summary>
    public static ExportFormat FormatFromPath(string path) =>
        string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)
            ? ExportFormat.Json
            : ExportFormat.Csv;

    /// <summary>Exports the current targets overview. Returns the number of exported targets.</summary>
    public static int ExportTargets(
        string path,
        ExportFormat format,
        ZscalerDetectionResult? status,
        TargetsSnapshot snapshot,
        IReadOnlyDictionary<string, TargetRouteChange> lastChanges)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(lastChanges);

        List<TargetObservation> targets = snapshot.Targets
            .OrderByDescending(t => t.ConnectionCount > 0)
            .ThenBy(t => t.Target, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string content;
        if (format == ExportFormat.Json)
        {
            var document = new TargetsExport(
                ExportedAt: DateTimeOffset.Now,
                AppVersion: AppVersion,
                SnapshotTakenAt: snapshot.TakenAt == DateTime.MinValue ? null : ToOffset(snapshot.TakenAt),
                ZscalerStatus: status?.Status,
                ZscalerDescription: status?.Description,
                ZscalerAdapter: snapshot.ZscalerAdapter,
                Targets: targets.Select(t => new TargetExport(
                    Target: t.Target,
                    Route: t.Route,
                    RouteText: t.Route.ToDisplayText(),
                    ConnectionCount: t.ConnectionCount,
                    Adapters: t.Adapters,
                    Addresses: t.Addresses,
                    LastRouteChange: lastChanges.TryGetValue(t.Target, out TargetRouteChange? change)
                        ? new RouteChangeExport(ToOffset(change.At), change.From, change.To, change.Note)
                        : null,
                    Note: t.Note)).ToList());
            content = JsonSerializer.Serialize(document, JsonOptions) + Environment.NewLine;
        }
        else
        {
            string[] header = ["Cieľ", "Trasa", "Spojenia", "Adaptér", "IP adresy", "Posledná zmena trasy", "Čas zmeny trasy", "Poznámka"];
            IEnumerable<string?[]> rows = targets.Select(t =>
            {
                lastChanges.TryGetValue(t.Target, out TargetRouteChange? change);
                return new string?[]
                {
                    t.Target,
                    t.Route.ToDisplayText(),
                    t.ConnectionCount.ToString(CultureInfo.InvariantCulture),
                    string.Join(", ", t.Adapters),
                    string.Join(", ", t.Addresses),
                    change?.Transition,
                    change?.At.ToString(CsvDateFormat, CultureInfo.InvariantCulture),
                    t.Note,
                };
            });
            content = BuildCsv(header, rows, CsvSeparator);
        }

        WriteFile(path, content, format == ExportFormat.Json ? Utf8NoBom : Utf8WithBom);
        return targets.Count;
    }

    /// <summary>
    /// Exports history entries in the given order (the caller passes the filtered rows).
    /// <paramref name="filter"/> describes the active filter and goes into the JSON header.
    /// Returns the number of exported entries.
    /// </summary>
    public static int ExportHistory(
        string path,
        ExportFormat format,
        IReadOnlyList<DetectionHistoryEntry> entries,
        string filter)
    {
        ArgumentNullException.ThrowIfNull(entries);

        string content;
        if (format == ExportFormat.Json)
        {
            var document = new HistoryExport(
                ExportedAt: DateTimeOffset.Now,
                AppVersion: AppVersion,
                Filter: filter,
                Count: entries.Count,
                Entries: entries.Select(e => new HistoryEntryExport(
                    At: ToOffset(e.At),
                    Kind: e.Kind,
                    EventText: e.EventText,
                    Target: e.Target,
                    Route: e.Route,
                    PreviousRoute: e.PreviousRoute,
                    RouteText: e.RouteText,
                    ConnectionCount: e.Kind == DetectionHistoryKind.ZscalerStatusChange ? null : e.ConnectionCount,
                    Zscaler: e.Zscaler,
                    PreviousZscaler: e.PreviousZscaler,
                    Note: e.Note)).ToList());
            content = JsonSerializer.Serialize(document, JsonOptions) + Environment.NewLine;
        }
        else
        {
            string[] header = ["Čas", "Cieľ", "Udalosť", "Trasa", "Spojenia", "Zscaler", "Dôvod"];
            IEnumerable<string?[]> rows = entries.Select(e => new string?[]
            {
                e.At.ToString(CsvDateFormat, CultureInfo.InvariantCulture),
                e.Target ?? "Zscaler",
                e.EventText,
                e.RouteText,
                e.Kind == DetectionHistoryKind.ZscalerStatusChange
                    ? null
                    : e.ConnectionCount.ToString(CultureInfo.InvariantCulture),
                e.ZscalerText,
                e.Note,
            });
            content = BuildCsv(header, rows, CsvSeparator);
        }

        WriteFile(path, content, format == ExportFormat.Json ? Utf8NoBom : Utf8WithBom);
        return entries.Count;
    }

    /// <summary>Builds RFC 4180 style CSV (CRLF line ends, fields quoted when needed).</summary>
    internal static string BuildCsv(IReadOnlyList<string> header, IEnumerable<string?[]> rows, char separator)
    {
        var builder = new StringBuilder();
        AppendCsvLine(builder, header, separator);
        foreach (string?[] row in rows)
        {
            AppendCsvLine(builder, row, separator);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Quotes a field when it contains the separator, a quote, a line break or leading/trailing spaces;
    /// inner quotes are doubled.
    /// </summary>
    internal static string EscapeCsv(string? value, char separator)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool needsQuotes = value.IndexOfAny([separator, '"', '\r', '\n']) >= 0 ||
                           char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]);
        return needsQuotes ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    private static void AppendCsvLine(StringBuilder builder, IReadOnlyList<string?> fields, char separator)
    {
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(separator);
            }

            builder.Append(EscapeCsv(fields[i], separator));
        }

        builder.Append("\r\n");
    }

    /// <summary>Writes through a temporary file next to the target, so a failed export never leaves half a file.</summary>
    private static void WriteFile(string path, string content, Encoding encoding)
    {
        string fullPath = Path.GetFullPath(path);
        string temp = fullPath + ".tmp";
        try
        {
            File.WriteAllText(temp, content, encoding);
            File.Move(temp, fullPath, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (IOException)
            {
                // Best effort; the file is only left behind when the move failed.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static DateTimeOffset ToOffset(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Local));

    private sealed record TargetsExport(
        DateTimeOffset ExportedAt,
        string AppVersion,
        DateTimeOffset? SnapshotTakenAt,
        ZscalerStatus? ZscalerStatus,
        string? ZscalerDescription,
        string? ZscalerAdapter,
        IReadOnlyList<TargetExport> Targets);

    private sealed record TargetExport(
        string Target,
        TargetRoute Route,
        string RouteText,
        int ConnectionCount,
        IReadOnlyList<string> Adapters,
        IReadOnlyList<string> Addresses,
        RouteChangeExport? LastRouteChange,
        string Note);

    private sealed record RouteChangeExport(DateTimeOffset At, TargetRoute From, TargetRoute To, string Note);

    private sealed record HistoryExport(
        DateTimeOffset ExportedAt,
        string AppVersion,
        string Filter,
        int Count,
        IReadOnlyList<HistoryEntryExport> Entries);

    private sealed record HistoryEntryExport(
        DateTimeOffset At,
        DetectionHistoryKind Kind,
        string EventText,
        string? Target,
        TargetRoute? Route,
        TargetRoute? PreviousRoute,
        string RouteText,
        int? ConnectionCount,
        ZscalerStatus Zscaler,
        ZscalerStatus? PreviousZscaler,
        string? Note);
}
