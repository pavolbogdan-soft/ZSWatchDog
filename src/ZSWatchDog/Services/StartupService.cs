using System.Diagnostics;
using System.Security;
using Microsoft.Win32;

namespace ZSWatchDog.Services;

/// <summary>Manages the "start with Windows" entry in HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run.</summary>
public sealed class StartupService
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ZSWatchDog";

    /// <summary>True when the Run entry exists and points to the current executable.</summary>
    public bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string? exePath = Environment.ProcessPath;
            return exePath is null
                || string.Equals(value.Trim().Trim('"'), exePath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to read Run key: {ex}");
            return false;
        }
    }

    /// <summary>Creates or removes the Run entry. Returns false when the registry could not be changed.</summary>
    public bool SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exePath))
                {
                    return false;
                }

                key.SetValue(ValueName, $"\"{exePath}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to write Run key: {ex}");
            return false;
        }
    }
}
