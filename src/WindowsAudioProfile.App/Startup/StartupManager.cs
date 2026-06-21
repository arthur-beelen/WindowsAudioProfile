using System.Diagnostics;

namespace WindowsAudioProfile.App.Startup;

/// <summary>
/// Registers the app to launch at logon WITH ADMINISTRATOR rights. The app's manifest requires
/// elevation, so an ordinary Startup/Run entry can't launch it silently — it would be blocked or
/// prompt for UAC at every logon. A Scheduled Task with "run with highest privileges" is the
/// supported way to auto-start an elevated app without a prompt. We drive <c>schtasks.exe</c>
/// (no extra dependency, same shell-out style as SoundVolumeView). Creating/deleting the task
/// needs admin — which this app already has.
/// </summary>
public static class StartupManager
{
    private const string TaskName = "WindowsAudioProfile";

    /// <summary>Full path to the running executable (used as the task's run target).</summary>
    private static string ExePath => Process.GetCurrentProcess().MainModule?.FileName
        ?? throw new InvalidOperationException("Could not determine the application path.");

    /// <summary>True if the logon scheduled task currently exists.</summary>
    public static bool IsEnabled() => RunSchtasks("/Query", "/TN", TaskName) == 0;

    /// <summary>Creates (or replaces) the logon task that starts the app elevated.</summary>
    public static void Enable()
    {
        // /TR value is the quoted exe path so the stored action keeps the path intact (spaces).
        int code = RunSchtasks("/Create", "/TN", TaskName,
            "/TR", $"\"{ExePath}\"", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F");
        if (code != 0)
            throw new InvalidOperationException($"Could not create the startup task (schtasks exit {code}).");
    }

    /// <summary>Removes the logon task if present.</summary>
    public static void Disable()
    {
        int code = RunSchtasks("/Delete", "/TN", TaskName, "/F");
        // A non-zero code just because the task was already gone is fine; only fail if it persists.
        if (code != 0 && IsEnabled())
            throw new InvalidOperationException($"Could not remove the startup task (schtasks exit {code}).");
    }

    private static int RunSchtasks(params string[] arguments)
    {
        var psi = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true, // swallow schtasks chatter
            RedirectStandardError = true,
        };
        foreach (string arg in arguments)
            psi.ArgumentList.Add(arg);

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start schtasks.exe.");
        proc.WaitForExit(10_000);
        return proc.ExitCode;
    }
}
