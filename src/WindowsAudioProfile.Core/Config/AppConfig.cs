using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Core.Config;

/// <summary>
/// The complete persisted state of the application: every profile plus app-wide options.
/// This is the single object that <see cref="ConfigStore"/> serializes to disk.
/// </summary>
public sealed class AppConfig
{
    public List<AudioProfile> Profiles { get; set; } = new();

    /// <summary>Whether to launch the app automatically when the user logs in.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>Whether the settings UI uses the dark theme.</summary>
    public bool IsDarkMode { get; set; }
}
