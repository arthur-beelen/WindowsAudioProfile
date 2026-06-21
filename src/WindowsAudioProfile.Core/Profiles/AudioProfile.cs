namespace WindowsAudioProfile.Core.Profiles;

/// <summary>
/// One saved audio profile. Each sub-setting is nullable: a <c>null</c> value means
/// "leave this aspect of the system untouched when the profile is applied". The
/// presence/absence of a value IS the per-setting on/off toggle the GUI exposes.
/// </summary>
public sealed class AudioProfile
{
    /// <summary>Stable identifier, generated once and kept across edits/renames.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "New Profile";

    /// <summary>
    /// Which numpad key activates this profile: 1-9, or 0 for the tenth slot.
    /// <c>null</c> means no hotkey is bound to this profile.
    /// </summary>
    public int? HotkeyDigit { get; set; }

    // --- The five controllable aspects. null == "don't change this". ---
    public DeviceSetting? Device { get; set; }
    public VolumeSetting? Volume { get; set; }
    public FormatSetting? Format { get; set; }
    public EnhancementsSetting? Enhancements { get; set; }
    public SpatialAudioSetting? Spatial { get; set; }
}

/// <summary>Switch the default playback device to the one with this endpoint id.</summary>
/// <param name="DeviceId">Core Audio endpoint id (stable across reboots).</param>
/// <param name="DeviceName">Friendly name, stored only so the GUI can show it if the device is unplugged.</param>
public sealed record DeviceSetting(string DeviceId, string DeviceName);

/// <summary>Set the master output volume.</summary>
/// <param name="Percent">0-100.</param>
public sealed record VolumeSetting(int Percent);

/// <summary>Set the device's shared-mode default format (the Sound control panel "Default Format").</summary>
public sealed record FormatSetting(int SampleRate, int BitDepth, int Channels);

/// <summary>Enable or disable the device's system audio effects ("Audio enhancements").</summary>
public sealed record EnhancementsSetting(bool Enabled);

/// <summary>
/// Set the spatial sound provider for the device. <see cref="Clsid"/> is the provider's
/// CLSID (<see cref="Guid.Empty"/> = Off); <see cref="ProviderName"/> is kept for display.
/// </summary>
public sealed record SpatialAudioSetting(Guid Clsid, string ProviderName);
