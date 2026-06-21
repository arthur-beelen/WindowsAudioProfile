using WindowsAudioProfile.Core.Audio;

namespace WindowsAudioProfile.Core.Profiles;

/// <summary>
/// Decides whether a profile is currently "active" — i.e. every setting the profile has
/// enabled already matches the live system state. Used to show which profile is in effect
/// (in the settings list and the tray icon/tooltip).
/// </summary>
public static class ActiveProfileMatcher
{
    // The master volume round-trips through a float scalar, so allow a 1% slack on read-back.
    private const int VolumeTolerance = 1;

    /// <summary>
    /// True if all of <paramref name="profile"/>'s enabled settings match the current system.
    /// A profile with no enabled settings is never considered active. Any read failure is
    /// treated as "not active" rather than throwing.
    /// </summary>
    public static bool IsActive(AudioProfile profile, IAudioController audio)
    {
        try
        {
            // Settings target the profile's device, or the current default if it doesn't switch.
            string? target = profile.Device?.DeviceId ?? audio.GetDefaultDeviceId();
            if (target is null)
                return false;

            bool hasAnySetting = false;

            if (profile.Device is { } device)
            {
                hasAnySetting = true;
                if (audio.GetDefaultDeviceId() != device.DeviceId)
                    return false;
            }
            if (profile.Volume is { } volume)
            {
                hasAnySetting = true;
                if (Math.Abs(audio.GetVolume(target) - volume.Percent) > VolumeTolerance)
                    return false;
            }
            if (profile.Format is { } format)
            {
                hasAnySetting = true;
                if (audio.GetFormat(target) != format)
                    return false;
            }
            if (profile.Enhancements is { } enhancements)
            {
                hasAnySetting = true;
                if (audio.GetEnhancements(target) != enhancements.Enabled)
                    return false;
            }
            if (profile.Spatial is { } spatial)
            {
                hasAnySetting = true;
                if (audio.GetSpatial(target) != spatial.Clsid)
                    return false;
            }

            return hasAnySetting;
        }
        catch
        {
            return false; // a device vanished mid-read, etc. — just report "not active"
        }
    }

    /// <summary>Returns the first profile (in order) whose enabled settings all match, or null.</summary>
    public static AudioProfile? FindActive(IEnumerable<AudioProfile> profiles, IAudioController audio)
        => profiles.FirstOrDefault(p => IsActive(p, audio));
}
