using Windows.Media.Audio;

namespace WindowsAudioProfile.Core.Audio;

/// <summary>
/// Reads and switches spatial sound through the public Windows API
/// (<see cref="SpatialAudioDeviceConfiguration"/>, Windows 10 1809+).
/// The docs say only the app that owns a format may set it, but on Windows 11 this was verified to
/// work from an ordinary desktop process for Windows Sonic, the DTS formats and Off.
/// tools/SpatialApiProbe repeats that check on another machine.
/// </summary>
internal static class SpatialAudio
{
    private static readonly TimeSpan SetTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The formats that existed when this was written. Only a fallback for when Windows' own list
    /// of providers can't be read; normal lookup doesn't depend on it.
    /// </summary>
    internal static IReadOnlyList<SpatialProvider> KnownFormats { get; } = new SpatialProvider[]
    {
        new(new Guid("B53D940C-B846-4831-9F76-D102B9B725A0"), "Windows Sonic for Headphones"),
        new(new Guid("1459AC38-3875-49BF-BB59-0FE80F4D395D"), "Dolby Atmos for Headphones"),
        new(new Guid("A289735D-FA3E-4E35-9D7D-B6F896ACB2E7"), "Dolby Atmos for Home Theater"),
        new(new Guid("4C81E564-C8EF-4AD9-9F2C-9EF995533790"), "Dolby Atmos for Speakers"),
        new(new Guid("4444ACB0-8DC0-4C2C-A0D8-2C76DB470F86"), "DTS Headphone:X"),
        new(new Guid("ADAFD3C6-AC4C-404A-836A-9615E9060564"), "DTS Virtual:X for speakers"),
        new(new Guid("10201B4A-3322-4967-BF40-2CAA9BAFCA44"), "DTS:X for Home Theater"),
    };

    /// <summary>
    /// Converts a Core Audio (NAudio) endpoint id to the device path WinRT expects. Passing the
    /// Core Audio id directly does not fail: Windows just reports "not supported" and "Off".
    /// The trailing GUID is DEVINTERFACE_AUDIO_RENDER (playback devices).
    /// </summary>
    internal static string ToWinRtDeviceId(string deviceId) =>
        $@"\\?\SWD#MMDEVAPI#{deviceId}#{{e6327cad-dcec-4949-ae8a-991e976a79d2}}";

    /// <summary>WinRT identifies a format by its provider CLSID as a braced string; all zeros = Off.</summary>
    internal static string ToSubtype(Guid providerClsid) => providerClsid.ToString("B").ToUpperInvariant();

    internal static Guid? ParseSubtype(string? subtype) => Guid.TryParse(subtype, out Guid clsid) ? clsid : null;

    /// <summary>
    /// The format chosen for the device (Guid.Empty = Off). This is the user's choice rather than
    /// what is active right now, because Windows can temporarily deviate from it.
    /// </summary>
    public static Guid? GetSelected(string deviceId) => ParseSubtype(Open(deviceId).DefaultSpatialAudioFormat);

    /// <summary>
    /// Lists the usable providers from Windows' catalog records for this device, "Off" first. If no
    /// record can be read, falls back to the known formats the device supports.
    /// </summary>
    public static IReadOnlyList<SpatialProvider> GetProviders(string deviceId, IEnumerable<byte[]> catalog)
    {
        SpatialAudioDeviceConfiguration device = Open(deviceId);
        return BuildProviderList(catalog, clsid => device.IsSpatialAudioFormatSupported(ToSubtype(clsid)));
    }

    internal static IReadOnlyList<SpatialProvider> BuildProviderList(
        IEnumerable<byte[]> catalog, Func<Guid, bool> isSupportedFormat)
    {
        List<SpatialProvider> found = catalog
            .Select(record => SpatialCatalog.Parse(record, isSupportedFormat))
            .OfType<SpatialProvider>()
            .DistinctBy(p => p.Clsid)
            .ToList();
        if (found.Count == 0)
            found = KnownFormats.Where(f => isSupportedFormat(f.Clsid)).ToList();

        return found.Where(p => p.IsAvailable).Prepend(SpatialProvider.Off).ToList();
    }

    /// <summary>
    /// Sets the spatial format and waits until it is active. Blocks, so don't call it on the UI
    /// thread. Throws with a user-readable message if Windows refuses or doesn't activate it.
    /// A provider that can't be used on this device turns spatial audio off and is reported.
    /// </summary>
    public static void Set(string deviceId, Guid providerClsid)
    {
        SetDefaultSpatialAudioFormatStatus status = TrySet(deviceId, providerClsid);
        if (status == SetDefaultSpatialAudioFormatStatus.Succeeded)
            return;

        if (IsUnavailable(status) && providerClsid != Guid.Empty
            && TrySet(deviceId, Guid.Empty) == SetDefaultSpatialAudioFormatStatus.Succeeded)
            throw new InvalidOperationException($"{Describe(status)} Spatial audio is now off.");

        throw new InvalidOperationException(Describe(status));
    }

    private static SetDefaultSpatialAudioFormatStatus TrySet(string deviceId, Guid providerClsid)
    {
        SpatialAudioDeviceConfiguration device = Open(deviceId);

        // Windows restarts every stream on the device even when the format stays the same, which
        // is audible. So leave it alone if it's already both chosen and active.
        if (ParseSubtype(device.DefaultSpatialAudioFormat) == providerClsid
            && ParseSubtype(device.ActiveSpatialAudioFormat) == providerClsid)
            return SetDefaultSpatialAudioFormatStatus.Succeeded;

        Task<SetDefaultSpatialAudioFormatResult> request =
            device.SetDefaultSpatialAudioFormatAsync(ToSubtype(providerClsid)).AsTask();
        if (Task.WhenAny(request, Task.Delay(SetTimeout)).GetAwaiter().GetResult() != request)
            throw new InvalidOperationException("Windows did not respond in time when setting spatial audio.");

        SetDefaultSpatialAudioFormatStatus status = request.GetAwaiter().GetResult().Status;
        if (status != SetDefaultSpatialAudioFormatStatus.Succeeded)
            return status;

        // "Succeeded" means the choice was accepted; check that it is actually in effect as well.
        DateTime deadline = DateTime.UtcNow + ActivationTimeout;
        while (ParseSubtype(Open(deviceId).ActiveSpatialAudioFormat) != providerClsid)
        {
            if (DateTime.UtcNow >= deadline)
                throw new InvalidOperationException("Windows saved the spatial audio choice but did not activate it.");
            Thread.Sleep(50);
        }
        return status;
    }

    private static SpatialAudioDeviceConfiguration Open(string deviceId) =>
        SpatialAudioDeviceConfiguration.GetForDeviceId(ToWinRtDeviceId(deviceId));

    private static bool IsUnavailable(SetDefaultSpatialAudioFormatStatus status) => status
        is SetDefaultSpatialAudioFormatStatus.LicenseExpired
        or SetDefaultSpatialAudioFormatStatus.LicenseNotValidForAudioEndpoint
        or SetDefaultSpatialAudioFormatStatus.NotSupportedOnAudioEndpoint;

    // Windows also answers "license not valid" for providers that aren't installed at all.
    private static string Describe(SetDefaultSpatialAudioFormatStatus status) => status switch
    {
        SetDefaultSpatialAudioFormatStatus.AccessDenied => "Windows did not allow this app to set this provider.",
        SetDefaultSpatialAudioFormatStatus.LicenseExpired => "The license for this provider has expired.",
        SetDefaultSpatialAudioFormatStatus.LicenseNotValidForAudioEndpoint =>
            "This provider is not installed or not activated for this device.",
        SetDefaultSpatialAudioFormatStatus.NotSupportedOnAudioEndpoint =>
            "This device does not support this provider.",
        _ => $"Windows could not set spatial audio ({status}).",
    };
}
