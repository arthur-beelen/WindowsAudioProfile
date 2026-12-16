using Windows.Media.Audio;

namespace WindowsAudioProfile.Core.Audio;

/// <summary>
/// Switches spatial sound through the public Windows API
/// (<see cref="SpatialAudioDeviceConfiguration"/>, Windows 10 1809+).
/// The docs say only the app that owns a format may set it, but on Windows 11 this was verified to
/// work from an ordinary desktop process for Windows Sonic, DTS Headphone:X and Off.
/// tools/SpatialApiProbe repeats that check on another machine.
/// </summary>
internal static class SpatialAudio
{
    private static readonly TimeSpan SetTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Converts a Core Audio (NAudio) endpoint id to the device path WinRT expects. Passing the
    /// Core Audio id directly does not fail: Windows just reports "not supported" and "Off".
    /// The trailing GUID is DEVINTERFACE_AUDIO_RENDER (playback devices).
    /// </summary>
    internal static string ToWinRtDeviceId(string deviceId) =>
        $@"\\?\SWD#MMDEVAPI#{deviceId}#{{e6327cad-dcec-4949-ae8a-991e976a79d2}}";

    /// <summary>WinRT identifies a format by its provider CLSID as a braced string; all zeros = Off.</summary>
    internal static string ToSubtype(Guid providerClsid) => providerClsid.ToString("B").ToUpperInvariant();

    /// <summary>
    /// Sets the spatial format and waits until it is active. Blocks, so don't call it on the UI
    /// thread. Throws with a user-readable message if Windows refuses or doesn't activate it.
    /// </summary>
    public static void Set(string deviceId, Guid providerClsid)
    {
        string winRtId = ToWinRtDeviceId(deviceId);
        var device = SpatialAudioDeviceConfiguration.GetForDeviceId(winRtId);

        // Windows restarts every stream on the device even when the format stays the same, which
        // is audible. So leave it alone if it's already both chosen and active.
        if (Parse(device.DefaultSpatialAudioFormat) == providerClsid
            && Parse(device.ActiveSpatialAudioFormat) == providerClsid)
            return;

        Task<SetDefaultSpatialAudioFormatResult> request =
            device.SetDefaultSpatialAudioFormatAsync(ToSubtype(providerClsid)).AsTask();
        if (Task.WhenAny(request, Task.Delay(SetTimeout)).GetAwaiter().GetResult() != request)
            throw new InvalidOperationException("Windows did not respond in time when setting spatial audio.");

        SetDefaultSpatialAudioFormatStatus status = request.GetAwaiter().GetResult().Status;
        if (status != SetDefaultSpatialAudioFormatStatus.Succeeded)
            throw new InvalidOperationException(Describe(status));

        // "Succeeded" means the choice was accepted; check that it is actually in effect as well.
        DateTime deadline = DateTime.UtcNow + ActivationTimeout;
        while (Parse(SpatialAudioDeviceConfiguration.GetForDeviceId(winRtId).ActiveSpatialAudioFormat) != providerClsid)
        {
            if (DateTime.UtcNow >= deadline)
                throw new InvalidOperationException("Windows saved the spatial audio choice but did not activate it.");
            Thread.Sleep(50);
        }
    }

    private static Guid? Parse(string? subtype) => Guid.TryParse(subtype, out Guid clsid) ? clsid : null;

    internal static string Describe(SetDefaultSpatialAudioFormatStatus status) => status switch
    {
        SetDefaultSpatialAudioFormatStatus.AccessDenied =>
            "Windows did not allow this app to set this spatial audio format.",
        SetDefaultSpatialAudioFormatStatus.LicenseExpired =>
            "The license for this spatial audio format has expired.",
        SetDefaultSpatialAudioFormatStatus.LicenseNotValidForAudioEndpoint =>
            "The license for this spatial audio format is not valid for this device.",
        SetDefaultSpatialAudioFormatStatus.NotSupportedOnAudioEndpoint =>
            "This device does not support this spatial audio format.",
        _ => $"Windows could not set spatial audio ({status}).",
    };
}
