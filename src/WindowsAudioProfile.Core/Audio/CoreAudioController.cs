using System.Runtime.InteropServices;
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

        // The audio service applies the format to the running device and stores it. Devices differ
        // in how they want the same format described, so try each way until one is accepted.
        IntPtr formatPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatExtensible>());
        var policyConfig = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            foreach (WaveFormatExtensible candidate in WaveFormatExtensible.PcmCandidates(format))
            {
                Marshal.StructureToPtr(candidate, formatPtr, fDeleteOld: false);
                // Check what the device ended up with as well as the returned HRESULT.
                if (policyConfig.SetDeviceFormat(deviceId, formatPtr, formatPtr) >= 0 && GetFormat(deviceId) == format)
                    return;
            }
        }
        finally
        {
            Marshal.ReleaseComObject(policyConfig);
            Marshal.FreeHGlobal(formatPtr);
        }
        throw new InvalidOperationException(
            "The device did not accept this format. Try another sample rate, bit depth or channel count.");
    }

    public void SetEnhancements(string deviceId, bool enabled)
    {
        bool current = GetEnhancements(deviceId)
            ?? throw new InvalidOperationException("This device has no audio effects to enable or disable.");
        if (current == enabled)
            return;

        // The property stores the DISABLED state: 0 = enhancements on, 1 = off.
        var key = new PropertyKey(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 5);
        PropVariant value = PropVariant.FromUInt32(enabled ? 0u : 1u);
        var policyConfig = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            Marshal.ThrowExceptionForHR(policyConfig.SetPropertyValue(deviceId, isFxStore: true, ref key, ref value));
        }
        finally
        {
            Marshal.ReleaseComObject(policyConfig);
        }

        if (GetEnhancements(deviceId) != enabled)
            throw new InvalidOperationException("Windows did not change the audio enhancements setting.");
    }

    public void SetSpatial(string deviceId, Guid providerClsid) => SpatialAudio.Set(deviceId, providerClsid);

    public Guid? GetSpatial(string deviceId) => SpatialAudio.GetSelected(deviceId);

    public IReadOnlyList<SpatialProvider> GetSpatialProviders(string deviceId)
    {
        using RegistryKey? props = OpenEndpointKey(deviceId, "Properties");
        IEnumerable<byte[]> catalog = (props?.GetValueNames() ?? Array.Empty<string>())
            .Where(n => n.StartsWith(SpatialCatalogPrefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => props!.GetValue(n))
            .OfType<byte[]>();
        return SpatialAudio.GetProviders(deviceId, catalog);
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
        using RegistryKey? props = OpenEndpointKey(deviceId, "Properties");
        // The value is an 8-byte PROPVARIANT header followed by the format.
        return props?.GetValue(DeviceFormatValueName) is byte[] blob && blob.Length > FormatHeaderSize
            ? WaveFormatExtensible.ReadSetting(blob.AsSpan(FormatHeaderSize))
            : null;
    }

    public bool? GetEnhancements(string deviceId)
    {
        using RegistryKey? fx = OpenEndpointKey(deviceId, "FxProperties");
        if (fx?.GetValue(DisableSysFxValueName) is int disabled)
            return disabled == 0;
        return null; // no effects present on this device
    }

    // --- Registry helpers ---

    private const string MmDevicesRenderPath =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    private const string DeviceFormatValueName = "{f19f064d-082c-4e27-bc73-6882a1bb8e4c},0";
    private const string DisableSysFxValueName = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    private const string SpatialCatalogPrefix = "{a45429a4-aa63-4480-b7f8-3f2552daee93}";
    private const int FormatHeaderSize = 8;  // PROPVARIANT header before the WAVEFORMATEXTENSIBLE

    /// <summary>Opens an endpoint's property key. Read-only: changes go through the audio service.</summary>
    private static RegistryKey? OpenEndpointKey(string deviceId, string subkey) =>
        Registry.LocalMachine.OpenSubKey($@"{MmDevicesRenderPath}\{ExtractEndpointGuid(deviceId)}\{subkey}");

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
