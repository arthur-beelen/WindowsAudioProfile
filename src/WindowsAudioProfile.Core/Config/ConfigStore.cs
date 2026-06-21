using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WindowsAudioProfile.Core.Config;

/// <summary>
/// Loads and saves the <see cref="AppConfig"/> as JSON under %APPDATA%.
/// This is the only class that knows where the file lives or how it's formatted.
/// </summary>
public sealed class ConfigStore
{
    private readonly string _filePath;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,                 // human-readable file
        Converters = { new JsonStringEnumConverter() }, // write enums as names, e.g. "WindowsSonic"
    };

    /// <summary>Creates a store pointing at %APPDATA%\WindowsAudioProfile\config.json.</summary>
    public ConfigStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WindowsAudioProfile",
            "config.json"))
    {
    }

    /// <summary>Creates a store at an explicit path (used by tests).</summary>
    public ConfigStore(string filePath) => _filePath = filePath;

    /// <summary>The resolved config file path.</summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Reads the config from disk. Returns a fresh empty config if the file does not
    /// exist yet (first run) or cannot be parsed.
    /// </summary>
    public AppConfig Load()
    {
        if (!File.Exists(_filePath))
            return new AppConfig();

        try
        {
            string json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
        }
        catch (JsonException)
        {
            // Corrupt/old file: don't crash the app, start clean.
            return new AppConfig();
        }
    }

    /// <summary>Writes the config to disk, creating the folder if needed.</summary>
    public void Save(AppConfig config)
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(_filePath, json);
    }
}
