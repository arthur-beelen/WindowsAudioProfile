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

    public string? GetDefaultDeviceId() => GetDefaultDeviceId(Role.Multimedia);

    private static string? GetDefaultDeviceId(Role role)
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, role))
            return null;

        using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, role);
        return device.ID;
    }

    public void SetDefaultDevice(string deviceId)
    {
        // Only switch the roles that differ: Windows announces a device change to every program
        // even when the default stays the same.
        ERole[] roles = new[] { ERole.Console, ERole.Multimedia, ERole.Communications }
            .Where(role => GetDefaultDeviceId((Role)role) != deviceId)
            .ToArray();
        if (roles.Length == 0)
            return;

        // There is no public API for this; use the undocumented COM object.
        var policyConfig = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            foreach (ERole role in roles)
                Marshal.ThrowExceptionForHR(policyConfig.SetDefaultEndpoint(deviceId, role));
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
        // Setting a format restarts every stream on the device, even when nothing changes, which
        // is audible. So leave it alone if it's already right.
        if (GetFormat(deviceId) == format)
            return;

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
        // A provider that isn't available (uninstalled / not activated) falls back to Off, so a
        // profile pointing at a now-missing provider quietly applies Off instead.
        bool available = GetSpatialProviders(deviceId).Any(p => p.Clsid == providerClsid);
        SpatialAudio.Set(deviceId, available ? providerClsid : Guid.Empty);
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
