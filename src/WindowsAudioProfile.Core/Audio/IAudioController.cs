using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Core.Audio;

/// <summary>
/// The contract for everything a profile needs to do to the audio system. The real
/// implementation (<see cref="CoreAudioController"/>) talks to Windows; tests provide a
/// fake so <c>ProfileApplier</c> can be verified without changing real audio settings.
/// </summary>
public interface IAudioController
{
    /// <summary>Lists all active output (render) devices.</summary>
    IReadOnlyList<AudioDeviceInfo> GetOutputDevices();

    /// <summary>Returns the endpoint id of the current default output device, or null if none.</summary>
    string? GetDefaultDeviceId();

    /// <summary>Makes the given device the default output for all roles.</summary>
    void SetDefaultDevice(string deviceId);

    /// <summary>Sets the master volume (0-100) of the given device.</summary>
    void SetVolume(string deviceId, int percent);

    /// <summary>Sets the device's shared-mode default format.</summary>
    void SetFormat(string deviceId, FormatSetting format);

    /// <summary>Enables or disables the device's system audio effects ("enhancements").</summary>
    void SetEnhancements(string deviceId, bool enabled);

    /// <summary>
    /// Sets the spatial sound provider for the device. Throws if it can't be applied; a provider
    /// that isn't available on the device also turns spatial sound off.
    /// </summary>
    void SetSpatial(string deviceId, Guid providerClsid);

    /// <summary>Lists the spatial sound providers available for the device (always includes Off).</summary>
    IReadOnlyList<SpatialProvider> GetSpatialProviders(string deviceId);

    // --- Readers, used to snapshot the current state into a new profile ---

    /// <summary>Current master volume (0-100) of the device.</summary>
    int GetVolume(string deviceId);

    /// <summary>Current default format, or null if it cannot be read.</summary>
    FormatSetting? GetFormat(string deviceId);

    /// <summary>Whether enhancements are enabled, or null if the device has no effects to toggle.</summary>
    bool? GetEnhancements(string deviceId);

    /// <summary>Currently chosen spatial provider CLSID (<see cref="Guid.Empty"/> = Off), or null if unknown.</summary>
    Guid? GetSpatial(string deviceId);
}
