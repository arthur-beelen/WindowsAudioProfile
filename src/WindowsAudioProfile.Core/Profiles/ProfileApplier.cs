using WindowsAudioProfile.Core.Audio;

namespace WindowsAudioProfile.Core.Profiles;

/// <summary>
/// Applies an <see cref="AudioProfile"/> to the system. Each enabled setting runs
/// independently: a failure in one is recorded but does not stop the others. Returns a
/// structured result so the UI layer can build the notification text.
/// </summary>
public sealed class ProfileApplier
{
    private readonly IAudioController _controller;

    public ProfileApplier(IAudioController controller) => _controller = controller;

    public ProfileApplyResult Apply(AudioProfile profile)
    {
        var results = new List<SettingResult>();

        // Settings other than the device target either the device this profile switches
        // to, or (if it doesn't switch) the current default device.
        string? targetDeviceId = profile.Device?.DeviceId ?? _controller.GetDefaultDeviceId();

        if (profile.Device is { } device)
        {
            Run(results, "Output device", device.DeviceName,
                () => _controller.SetDefaultDevice(device.DeviceId));
        }

        if (profile.Volume is { } volume)
        {
            RunOnDevice(results, "Volume", $"{volume.Percent}%", targetDeviceId,
                id => _controller.SetVolume(id, volume.Percent));
        }

        if (profile.Format is { } format)
        {
            RunOnDevice(results, "Format", Describe(format),
                targetDeviceId, id => _controller.SetFormat(id, format));
        }

        if (profile.Enhancements is { } enhancements)
        {
            RunOnDevice(results, "Enhancements", enhancements.Enabled ? "On" : "Off", targetDeviceId,
                id => _controller.SetEnhancements(id, enhancements.Enabled));
        }

        if (profile.Spatial is { } spatial)
        {
            RunOnDevice(results, "Spatial audio", spatial.ProviderName, targetDeviceId,
                id => _controller.SetSpatial(id, spatial.Clsid));
        }

        ReportFormatChangedBySpatial(results, profile, targetDeviceId);
        return new ProfileApplyResult(profile.Name, results);
    }

    /// <summary>
    /// Windows only allows spatial audio on stereo at up to 48 kHz. Turning it on silently changes
    /// any other format, so a format that was applied first may no longer be in effect.
    /// </summary>
    private void ReportFormatChangedBySpatial(List<SettingResult> results, AudioProfile profile, string? deviceId)
    {
        int index = results.FindIndex(r => r.Setting == "Format" && r.Success);
        if (index < 0 || deviceId is null || profile.Spatial is null || profile.Spatial.Clsid == Guid.Empty)
            return;

        if (_controller.GetFormat(deviceId) is { } actual && actual != profile.Format)
            results[index] = new SettingResult("Format", false,
                $"Spatial audio doesn't work with this format, so Windows changed it to {Describe(actual)}");
    }

    private static string Describe(FormatSetting format) =>
        $"{format.SampleRate} Hz, {format.BitDepth}-bit, {format.Channels}ch";

    /// <summary>Runs an action, recording success with the given detail or failure with the error message.</summary>
    private static void Run(List<SettingResult> results, string setting, string detail, Action action)
    {
        try
        {
            action();
            results.Add(new SettingResult(setting, true, detail));
        }
        catch (Exception ex)
        {
            results.Add(new SettingResult(setting, false, ex.Message));
        }
    }

    /// <summary>Like <see cref="Run"/> but requires a target device; records failure if none is available.</summary>
    private static void RunOnDevice(List<SettingResult> results, string setting, string detail,
        string? deviceId, Action<string> action)
    {
        if (deviceId is null)
        {
            results.Add(new SettingResult(setting, false, "No target device available"));
            return;
        }
        Run(results, setting, detail, () => action(deviceId));
    }
}
