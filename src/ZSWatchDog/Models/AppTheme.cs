using System.Text.Json.Serialization;

namespace ZSWatchDog.Models;

/// <summary>Colour theme of the app's windows, stored in config.json as text ("System", "Dark", "Light").</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AppTheme>))]
public enum AppTheme
{
    /// <summary>Follows the Windows setting "Choose your app mode" (Light / Dark), also when it changes while running.</summary>
    System,

    /// <summary>Always dark.</summary>
    Dark,

    /// <summary>Always light.</summary>
    Light,
}
