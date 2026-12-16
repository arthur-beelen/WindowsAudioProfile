using Microsoft.Win32;

namespace WindowsAudioProfile.App.Startup;

/// <summary>
/// Starts the app at logon through the current user's "Run" registry key, the normal way for a
/// program without administrator rights.
/// </summary>
public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string EntryName = "WindowsAudioProfile";

    public static bool IsEnabled()
    {
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return run?.GetValue(EntryName) is string;
    }

    /// <summary>Starts this copy of the app at logon, replacing an entry for another copy.</summary>
    public static void Enable()
    {
        string exePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not determine the application path.");
        using RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        run.SetValue(EntryName, $"\"{exePath}\"");
    }

    public static void Disable()
    {
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        run?.DeleteValue(EntryName, throwOnMissingValue: false);
    }
}
