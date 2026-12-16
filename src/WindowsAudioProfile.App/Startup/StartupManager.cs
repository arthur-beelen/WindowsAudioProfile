using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Xml.Linq;
using Microsoft.Win32;

namespace WindowsAudioProfile.App.Startup;

/// <summary>
/// Starts the app at logon through the current user's "Run" registry key, the normal way for a
/// program without administrator rights.
/// Versions up to 1.0 needed those rights and used a scheduled task instead. Only an elevated
/// process can delete that task, so it is replaced the next time it starts the app (elevated), or
/// with a UAC prompt when the user turns the setting off before then.
/// </summary>
public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string EntryName = "WindowsAudioProfile"; // also the old task's name

    private static string ExePath => Environment.ProcessPath
        ?? throw new InvalidOperationException("Could not determine the application path.");

    /// <summary>True if the app starts at logon, through either the Run entry or the old task.</summary>
    public static bool IsEnabled()
    {
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return run?.GetValue(EntryName) is string || QueryOldTask() is not null;
    }

    public static void Enable()
    {
        RemoveOldTask();
        WriteRunEntry(ExePath);
    }

    public static void Disable()
    {
        RemoveOldTask();
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        run?.DeleteValue(EntryName, throwOnMissingValue: false);
    }

    /// <summary>
    /// Replaces the old scheduled task with a Run entry for the same program. Does nothing without
    /// administrator rights, so it never causes a UAC prompt by itself.
    /// </summary>
    public static void MigrateOldTask()
    {
        if (!Environment.IsPrivilegedProcess || QueryOldTask() is not { } taskXml)
            return;

        // Keep pointing at the copy the user chose, even if another copy happens to be running.
        string? taskExe = XDocument.Parse(taskXml).Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Command")?.Value.Trim().Trim('"');
        WriteRunEntry(File.Exists(taskExe) ? taskExe : ExePath);
        RemoveOldTask();
    }

    private static void WriteRunEntry(string exePath)
    {
        using RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        run.SetValue(EntryName, $"\"{exePath}\"");
    }

    /// <summary>The old task's XML definition, or null if it doesn't exist.</summary>
    private static string? QueryOldTask()
    {
        var psi = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            ArgumentList = { "/Query", "/TN", EntryName, "/XML" },
        };
        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start schtasks.exe.");
        string xml = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        return proc.ExitCode == 0 ? xml.Trim() : null;
    }

    private static void RemoveOldTask()
    {
        if (QueryOldTask() is null)
            return;

        try
        {
            using Process? proc = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Delete /TN {EntryName} /F")
            {
                UseShellExecute = true, // required for "runas"
                Verb = Environment.IsPrivilegedProcess ? "" : "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            proc?.WaitForExit();
        }
        catch (Win32Exception)
        {
            // The UAC prompt was declined; reported below.
        }

        if (QueryOldTask() is not null)
            throw new InvalidOperationException("the old startup task can only be removed with administrator approval.");
    }
}
