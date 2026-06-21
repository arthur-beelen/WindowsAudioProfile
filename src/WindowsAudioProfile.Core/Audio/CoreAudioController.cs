using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Core.Audio;

/// <summary>
/// Real implementation of <see cref="IAudioController"/> backed by Windows Core Audio.
/// Uses NAudio for enumeration/volume and the undocumented <see cref="IPolicyConfig"/>
/// COM interface to switch the default device.
/// </summary>
public sealed class CoreAudioController : IAudioController
{
    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        string? defaultId = GetDefaultDeviceId();

        var devices = new List<AudioDeviceInfo>();
        foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                devices.Add(new AudioDeviceInfo(device.ID, device.FriendlyName, device.ID == defaultId));
            }
        }
        return devices;
    }

    public string? GetDefaultDeviceId()
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            return null;

        using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return device.ID;
    }

    public void SetDefaultDevice(string deviceId)
    {
        // Create the undocumented COM object and switch all three roles.
        var policyConfig = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            Marshal.ThrowExceptionForHR(policyConfig.SetDefaultEndpoint(deviceId, ERole.Console));
            Marshal.ThrowExceptionForHR(policyConfig.SetDefaultEndpoint(deviceId, ERole.Multimedia));
            Marshal.ThrowExceptionForHR(policyConfig.SetDefaultEndpoint(deviceId, ERole.Communications));
        }
        finally
        {
            Marshal.ReleaseComObject(policyConfig);
        }
    }

    public void SetVolume(string deviceId, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        using var enumerator = new MMDeviceEnumerator();
        using MMDevice device = enumerator.GetDevice(deviceId);
        device.AudioEndpointVolume.Mute = false;
        device.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100f;
    }

    public void SetFormat(string deviceId, FormatSetting format)
    {
        // 1) Persist the default format in the registry (this is what the Sound panel shows).
        WriteFormatToRegistry(deviceId, format);
        // 2) Ask the audio service to apply it to the running endpoint (best-effort).
        TryApplyFormatLive(deviceId, format);

        // 3) Read it back and fail honestly if the device didn't take it.
        FormatSetting? actual = GetFormat(deviceId);
        if (actual is null || actual.SampleRate != format.SampleRate
            || actual.BitDepth != format.BitDepth || actual.Channels != format.Channels)
        {
            throw new InvalidOperationException(
                "The device did not accept this format (it may be unsupported). Try another sample rate / bit depth.");
        }
    }

    private static void WriteFormatToRegistry(string deviceId, FormatSetting format)
    {
        WaveFormatExtensible wfx = WaveFormatExtensible.CreatePcm(format.SampleRate, format.BitDepth, format.Channels);
        int wfxSize = Marshal.SizeOf<WaveFormatExtensible>();

        // Blob = 8-byte PROPVARIANT header + serialized WAVEFORMATEXTENSIBLE.
        byte[] blob = new byte[FormatHeaderSize + wfxSize];
        Array.Copy(PropVariantBlobHeader, blob, PropVariantBlobHeader.Length);
        IntPtr ptr = Marshal.AllocHGlobal(wfxSize);
        try
        {
            Marshal.StructureToPtr(wfx, ptr, fDeleteOld: false);
            Marshal.Copy(ptr, blob, FormatHeaderSize, wfxSize);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        using RegistryKey? props = OpenEndpointKey(deviceId, "Properties", writable: true);
        if (props is null)
            throw new InvalidOperationException("Cannot open device properties to set the format.");
        props.SetValue(DeviceFormatValueName, blob, RegistryValueKind.Binary);
    }

    private static void TryApplyFormatLive(string deviceId, FormatSetting format)
    {
        WaveFormatExtensible wfx = WaveFormatExtensible.CreatePcm(format.SampleRate, format.BitDepth, format.Channels);
        IntPtr formatPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatExtensible>());
        IPolicyConfig? policyConfig = null;
        try
        {
            policyConfig = (IPolicyConfig)new PolicyConfigClient();
            Marshal.StructureToPtr(wfx, formatPtr, fDeleteOld: false);
            policyConfig.SetDeviceFormat(deviceId, formatPtr, formatPtr); // HRESULT ignored: best-effort
        }
        catch
        {
            // The registry value is authoritative; live re-init is a bonus.
        }
        finally
        {
            if (policyConfig is not null)
                Marshal.ReleaseComObject(policyConfig);
            Marshal.FreeHGlobal(formatPtr);
        }
    }

    public void SetEnhancements(string deviceId, bool enabled)
    {
        using RegistryKey? fx = OpenEndpointKey(deviceId, "FxProperties", writable: true);
        if (fx is null)
            throw new InvalidOperationException("This device has no audio effects to enable or disable.");

        // The flag stores the DISABLED state: 0 = enhancements on, 1 = off.
        fx.SetValue(DisableSysFxValueName, enabled ? 0 : 1, RegistryValueKind.DWord);
    }

    public void SetSpatial(string deviceId, Guid providerClsid)
    {
        // Windows exposes NO public API to ACTIVATE a spatial provider. Writing the property
        // store (the CLSID + an "enabled" flag) persists the choice, but the audio engine never
        // actually switches it on — verified by experiment: the engine never rebuilds the
        // render-parameter blobs ({908dba32...},2 / {fd8a7b27...},2) that real activation writes.
        // The one mechanism that genuinely activates it, exactly like the quick-settings
        // dropdown, is NirSoft's SoundVolumeView /SetSpatial, which we bundle and drive here.
        string deviceName = GetSvvDeviceId(deviceId)
            ?? throw new InvalidOperationException("Could not find the audio device to set spatial audio on.");

        // Resolve the requested provider against what's actually available on the device.
        // A provider that isn't available (uninstalled / not activated) falls back to Off,
        // so a profile pointing at a now-missing provider quietly applies Off instead.
        Guid effectiveClsid = Guid.Empty;
        string providerName = "";
        if (providerClsid != Guid.Empty &&
            GetSpatialProviders(deviceId).FirstOrDefault(p => p.Clsid == providerClsid) is { } match)
        {
            effectiveClsid = match.Clsid;
            providerName = match.Name;
        }

        RunSoundVolumeView("/SetSpatial", deviceName, providerName);

        // SoundVolumeView is a GUI tool and returns no meaningful exit code, so confirm the
        // change by reading the active provider back (it updates near-instantly; allow a few tries).
        // Compare against the EFFECTIVE target so an unavailable provider verifies as Off.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            if (GetSpatial(deviceId) == effectiveClsid)
                return;
            Thread.Sleep(100);
        }
        throw new InvalidOperationException(
            "Spatial audio did not change. SoundVolumeView ran but the provider was not applied.");
    }

    /// <summary>
    /// Builds SoundVolumeView's unambiguous "Command-Line Friendly ID" for a render endpoint:
    /// <c>{adapter}\Device\{endpoint}\Render</c> — e.g.
    /// <c>Realtek High Definition Audio\Device\Speakers\Render</c>.
    /// NAudio's FriendlyName is the combined "endpoint (adapter)" form, which SoundVolumeView
    /// does NOT match; and the bare endpoint name is ambiguous (e.g. several "Speakers").
    /// </summary>
    private static string? GetSvvDeviceId(string deviceId)
    {
        using RegistryKey? props = OpenEndpointKey(deviceId, "Properties", writable: false);
        if (props?.GetValue(DeviceDescValueName) is not string endpoint || endpoint.Length == 0)
            return null;
        if (props.GetValue(DeviceInterfaceNameValueName) is not string adapter || adapter.Length == 0)
            return null;
        return $@"{adapter}\Device\{endpoint}\Render";
    }

    /// <summary>Runs the bundled SoundVolumeView.exe with the given arguments and waits for it to finish.</summary>
    private static void RunSoundVolumeView(params string[] arguments)
    {
        var psi = new ProcessStartInfo(ResolveSoundVolumeView())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string arg in arguments)
            psi.ArgumentList.Add(arg);

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start SoundVolumeView.");
        if (!proc.WaitForExit(10_000))
        {
            try { proc.Kill(); } catch { /* best effort */ }
            throw new InvalidOperationException("SoundVolumeView did not finish in time.");
        }
    }

    /// <summary>Locates SoundVolumeView.exe: an env-var override (tests/spike), else bundled next to the app.</summary>
    private static string ResolveSoundVolumeView()
    {
        string? overridePath = Environment.GetEnvironmentVariable("WAP_SVV_PATH");
        if (!string.IsNullOrEmpty(overridePath) && File.Exists(overridePath))
            return overridePath;

        string bundled = Path.Combine(AppContext.BaseDirectory, "SoundVolumeView", "SoundVolumeView.exe");
        if (File.Exists(bundled))
            return bundled;

        throw new InvalidOperationException(
            "SoundVolumeView.exe was not found. It should ship in a 'SoundVolumeView' folder next to the app.");
    }

    /// <summary>TEMP diagnostic: dumps the in-memory PROPVARIANT the service returns for the spatial property.</summary>
    public string DescribeSpatial(string deviceId)
    {
        var key = new PropertyKey(SpatialPropertyFormatId, SpatialPropertyId);
        var policyConfig = (IPolicyConfig)new PolicyConfigClient();
        PropVariant value = default;
        try
        {
            int hr = policyConfig.GetPropertyValue(deviceId, false, ref key, out value);
            if (hr != 0)
                return $"GetPropertyValue HR=0x{hr:X8}";
            string bytes = "";
            if (value.BlobData != IntPtr.Zero && value.BlobSize is > 0 and < 256)
            {
                byte[] b = new byte[value.BlobSize];
                Marshal.Copy(value.BlobData, b, 0, (int)value.BlobSize);
                bytes = string.Join(" ", b.Select(x => x.ToString("X2")));
            }
            return $"Vt={value.Vt} BlobSize={value.BlobSize} data=[{bytes}]";
        }
        finally
        {
            Ole32.PropVariantClear(ref value);
            Marshal.ReleaseComObject(policyConfig);
        }
    }

    public IReadOnlyList<SpatialProvider> GetSpatialProviders(string deviceId)
    {
        var providers = new List<SpatialProvider> { new(Guid.Empty, "Off") };

        using RegistryKey? props = OpenEndpointKey(deviceId, "Properties", writable: false);
        if (props is null)
            return providers;

        foreach (string valueName in props.GetValueNames()
                     .Where(n => n.StartsWith(SpatialCatalogPrefix, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (props.GetValue(valueName) is not byte[] record || record.Length < 10)
                continue;

            string name = ReadUtf16(record, SpatialCatalogNameOffset);
            Guid clsid = ExtractCatalogClsid(record, name);
            if (clsid != Guid.Empty && IsCatalogProviderAvailable(record) && !providers.Any(p => p.Clsid == clsid))
                providers.Add(new SpatialProvider(clsid, name));
        }
        return providers;
    }

    // --- Readers (snapshot current state) ---

    public int GetVolume(string deviceId)
    {
        using var enumerator = new MMDeviceEnumerator();
        using MMDevice device = enumerator.GetDevice(deviceId);
        return (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
    }

    public FormatSetting? GetFormat(string deviceId)
    {
        using RegistryKey? props = OpenEndpointKey(deviceId, "Properties", writable: false);
        if (props?.GetValue(DeviceFormatValueName) is not byte[] blob || blob.Length < FormatHeaderSize + 16)
            return null;

        // The blob is an 8-byte PROPVARIANT header followed by a WAVEFORMATEXTENSIBLE.
        int channels = BitConverter.ToUInt16(blob, FormatHeaderSize + 2);
        int sampleRate = (int)BitConverter.ToUInt32(blob, FormatHeaderSize + 4);
        int bitDepth = BitConverter.ToUInt16(blob, FormatHeaderSize + 14);
        return new FormatSetting(sampleRate, bitDepth, channels);
    }

    public bool? GetEnhancements(string deviceId)
    {
        using RegistryKey? fx = OpenEndpointKey(deviceId, "FxProperties", writable: false);
        if (fx?.GetValue(DisableSysFxValueName) is int disabled)
            return disabled == 0;
        return null; // no effects present on this device
    }

    public Guid? GetSpatial(string deviceId)
    {
        using RegistryKey? props = OpenEndpointKey(deviceId, "Properties", writable: false);
        if (props?.GetValue(SpatialActiveValueName) is not byte[] blob || blob.Length < 16)
            return null;
        return new Guid(blob[^16..]); // active CLSID = last 16 bytes (Guid.Empty = Off)
    }

    // --- Registry helpers ---

    private const string MmDevicesRenderPath =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    private const string DeviceFormatValueName = "{f19f064d-082c-4e27-bc73-6882a1bb8e4c},0";
    private const string DisableSysFxValueName = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    private const string SpatialActiveValueName = "{8a845654-d6c3-4cd7-b4eb-243d4bd99032},2";
    // Used to build SoundVolumeView's device id: endpoint name (DeviceDesc) + adapter name.
    private const string DeviceDescValueName = "{a45c254e-df1c-4efd-8020-67d146a850e0},2";
    private const string DeviceInterfaceNameValueName = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6";
    private const string SpatialCatalogPrefix = "{a45429a4-aa63-4480-b7f8-3f2552daee93}";
    private const int FormatHeaderSize = 8;  // PROPVARIANT header before the WAVEFORMATEXTENSIBLE
    private const int SpatialCatalogNameOffset = 8;   // friendly name (UTF-16) in each catalog record
    private const int SpatialCatalogClsidOffset = 776; // provider CLSID in each catalog record
    private const int SpatialCatalogAvailableOffset = SpatialCatalogClsidOffset + 16; // availability DWORD (1 = usable)

    /// <summary>PROPERTYKEY of the active spatial property ({8a845654...},2) — holds the provider CLSID.</summary>
    private static readonly Guid SpatialPropertyFormatId = new("8a845654-d6c3-4cd7-b4eb-243d4bd99032");
    private const uint SpatialPropertyId = 2;

    /// <summary>8-byte PROPVARIANT header that prefixes the serialized format blob in the registry.</summary>
    private static readonly byte[] PropVariantBlobHeader = { 0x41, 0, 0, 0, 0x01, 0, 0, 0 };

    /// <summary>
    /// Known spatial provider CLSIDs (stable across machines), used as a fallback when the
    /// catalog record can't be parsed at the expected offset on a given Windows build.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Guid> KnownSpatialClsids =
        new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase)
        {
            ["Windows Sonic for Headphones"] = new("B53D940C-B846-4831-9F76-D102B9B725A0"),
            ["Dolby Atmos for Headphones"] = new("1459AC38-3875-49BF-BB59-0FE80F4D395D"),
            ["Dolby Atmos for Speakers"] = new("4C81E564-C8EF-4AD9-9F2C-9EF995533790"),
            ["DTS Headphone:X"] = new("4444ACB0-8DC0-4C2C-A0D8-2C76DB470F86"),
            ["DTS Virtual:X for speakers"] = new("ADAFD3C6-AC4C-404A-836A-9615E9060564"),
        };

    /// <summary>
    /// Reads the availability flag that follows the CLSID in a catalog record (the DWORD at
    /// <see cref="SpatialCatalogAvailableOffset"/>): 1 = the provider is installed AND activated
    /// (usable), 0 = present in the catalog but not available (e.g. an unactivated Dolby Atmos).
    /// If the record is too short to contain the flag, assume available (never over-filter).
    /// </summary>
    private static bool IsCatalogProviderAvailable(byte[] record)
    {
        if (record.Length < SpatialCatalogAvailableOffset + 4)
            return true;
        return BitConverter.ToUInt32(record, SpatialCatalogAvailableOffset) == 1;
    }

    /// <summary>Reads the CLSID from a catalog record, falling back to the known map by name.</summary>
    private static Guid ExtractCatalogClsid(byte[] record, string name)
    {
        if (record.Length >= SpatialCatalogClsidOffset + 16)
        {
            var parsed = new Guid(record[SpatialCatalogClsidOffset..(SpatialCatalogClsidOffset + 16)]);
            if (parsed != Guid.Empty)
                return parsed;
        }
        return KnownSpatialClsids.TryGetValue(name, out Guid known) ? known : Guid.Empty;
    }

    /// <summary>Reads a UTF-16 null-terminated string from a byte buffer at the given offset.</summary>
    private static string ReadUtf16(byte[] buffer, int offset)
    {
        int end = offset;
        while (end + 1 < buffer.Length && !(buffer[end] == 0 && buffer[end + 1] == 0))
            end += 2;
        return System.Text.Encoding.Unicode.GetString(buffer, offset, end - offset);
    }

    private static RegistryKey? OpenEndpointKey(string deviceId, string subkey, bool writable)
    {
        string endpoint = ExtractEndpointGuid(deviceId);
        string path = $@"{MmDevicesRenderPath}\{endpoint}\{subkey}";

        if (!writable)
            return Registry.LocalMachine.OpenSubKey(path, writable: false);

        // These keys grant SetValue + QueryValues but NOT CreateSubKey (even to admins),
        // so request exactly those rights. "writable: true" would request full KEY_WRITE
        // (incl. CreateSubKey) and be denied with "registry access is not allowed".
        return Registry.LocalMachine.OpenSubKey(path,
            RegistryKeyPermissionCheck.ReadWriteSubTree,
            RegistryRights.QueryValues | RegistryRights.SetValue);
    }

    /// <summary>
    /// NAudio ids look like "{0.0.0.00000000}.{endpoint-guid}"; the MMDevices registry key is
    /// the trailing "{guid}". Returns that, or the original string if no match.
    /// </summary>
    private static string ExtractEndpointGuid(string deviceId)
    {
        int idx = deviceId.LastIndexOf(".{", StringComparison.Ordinal);
        return idx >= 0 ? deviceId[(idx + 1)..] : deviceId;
    }
}
