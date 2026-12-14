using System.Diagnostics;
using System.Text.Json;
using ZSWatchDog.Models;

namespace ZSWatchDog.Services;

/// <summary>Loads and saves <see cref="AppConfig"/> as formatted JSON in %AppData%\ZSWatchDog\config.json.</summary>
public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public ConfigService()
    {
        ConfigDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ZSWatchDog");
        ConfigFilePath = Path.Combine(ConfigDirectory, "config.json");
    }

    public string ConfigDirectory { get; }

    public string ConfigFilePath { get; }

    /// <summary>
    /// Loads the configuration. A missing file is created with defaults; an unreadable or corrupt
    /// file falls back to defaults without overwriting it.
    /// </summary>
    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigFilePath))
            {
                var defaults = new AppConfig();
                Save(defaults);
                return defaults;
            }

            string json = File.ReadAllText(ConfigFilePath);
            AppConfig config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
            config.Normalize();
            return config;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to load config: {ex}");
            return new AppConfig();
        }
    }

    /// <summary>Saves the configuration. Returns false when the file could not be written.</summary>
    public bool Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        try
        {
            config.Normalize();
            Directory.CreateDirectory(ConfigDirectory);

            string json = JsonSerializer.Serialize(config, JsonOptions);
            string tempPath = ConfigFilePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, ConfigFilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to save config: {ex}");
            return false;
        }
    }
}
