using System.Diagnostics;
using ZSWatchDog.Services;

namespace ZSWatchDog.UI;

/// <summary>
/// Shared "Export..." flow: lets the user pick a CSV or JSON file, runs the export and reports the result.
/// Remembers the last folder and format for the session.
/// </summary>
internal static class ExportDialog
{
    private static int _lastFilterIndex = 1;
    private static string? _lastDirectory;

    /// <summary>
    /// Shows a save dialog and calls <paramref name="export"/> with the chosen path and format.
    /// <paramref name="export"/> returns the number of exported rows.
    /// </summary>
    /// <param name="owner">Parent window.</param>
    /// <param name="baseName">File name without extension, e.g. "zswatchdog-ciele".</param>
    /// <param name="what">Slovak description for the dialog title, e.g. "prehľad cieľov".</param>
    public static void Run(IWin32Window owner, string baseName, string what, Func<string, ExportFormat, int> export)
    {
        char separator = ExportService.CsvSeparator;
        using var dialog = new SaveFileDialog
        {
            Title = $"Exportovať {what}",
            Filter = $"CSV pre Excel, oddeľovač \"{separator}\" (*.csv)|*.csv|JSON (*.json)|*.json",
            FilterIndex = _lastFilterIndex,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"{baseName}-{DateTime.Now:yyyyMMdd-HHmm}",
            InitialDirectory = _lastDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        // With AddExtension the dialog appends the extension of the selected filter; DefaultExt is the fallback.
        dialog.DefaultExt = _lastFilterIndex == 2 ? "json" : "csv";

        if (dialog.ShowDialog(owner) != DialogResult.OK)
        {
            return;
        }

        string path = dialog.FileName;
        _lastFilterIndex = dialog.FilterIndex;
        _lastDirectory = Path.GetDirectoryName(path);

        // The extension wins (a typed "x.json" with the CSV filter selected is still JSON).
        ExportFormat format = Path.HasExtension(path)
            ? ExportService.FormatFromPath(path)
            : dialog.FilterIndex == 2 ? ExportFormat.Json : ExportFormat.Csv;

        int count;
        try
        {
            count = export(path, format);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
                                       or NotSupportedException or ArgumentException)
        {
            MessageBox.Show(
                owner,
                $"Export sa nepodaril:{Environment.NewLine}{path}{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                "ZSWatchDog – export",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        DialogResult answer = MessageBox.Show(
            owner,
            $"Exportovaných záznamov: {count}{Environment.NewLine}{path}{Environment.NewLine}{Environment.NewLine}" +
            "Otvoriť priečinok so súborom?",
            "ZSWatchDog – export",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Information,
            MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })
                    ?.Dispose();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ZSWatchDog: failed to open export folder: {ex}");
            }
        }
    }
}
