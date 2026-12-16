using WindowsAudioProfile.Core.Audio;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Tests;

/// <summary>
/// Test double for <see cref="IAudioController"/>: records every call instead of touching
/// real audio, and can be told to throw for a given setting to simulate failures.
/// </summary>
internal sealed class FakeAudioController : IAudioController
{
    public List<string> Calls { get; } = new();
    public string? DefaultDeviceId { get; set; } = "default-device";

    /// <summary>Setting names ("device", "volume", "format", "enhancements", "spatial") that should throw.</summary>
    public HashSet<string> FailOn { get; } = new();

    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices() =>
        new[] { new AudioDeviceInfo("default-device", "Fake Device", true) };

    public string? GetDefaultDeviceId() => DefaultDeviceId;

    public void SetDefaultDevice(string deviceId) => Record("device", $"device:{deviceId}");
    public void SetVolume(string deviceId, int percent) => Record("volume", $"volume:{deviceId}:{percent}");
    public void SetFormat(string deviceId, FormatSetting format)
    {
        Record("format", $"format:{deviceId}");
        FormatValue = format;
    }
    public void SetEnhancements(string deviceId, bool enabled) => Record("enhancements", $"enhancements:{deviceId}:{enabled}");
    public void SetSpatial(string deviceId, Guid providerClsid)
    {
        Record("spatial", $"spatial:{deviceId}:{providerClsid}");
        if (FormatForcedBySpatial is { } forced && providerClsid != Guid.Empty)
            FormatValue = forced;
    }

    /// <summary>Simulates Windows changing the format when spatial audio is turned on.</summary>
    public FormatSetting? FormatForcedBySpatial { get; set; }

    // Current-state values the readers return (settable so tests can simulate live state).
    public int VolumeValue { get; set; } = 50;
    public FormatSetting? FormatValue { get; set; } = new(48000, 24, 2);
    public bool? EnhancementsValue { get; set; } = true;
    public Guid? SpatialValue { get; set; } = Guid.Empty;

    public int GetVolume(string deviceId) => VolumeValue;
    public FormatSetting? GetFormat(string deviceId) => FormatValue;
    public bool? GetEnhancements(string deviceId) => EnhancementsValue;
    public Guid? GetSpatial(string deviceId) => SpatialValue;

    public IReadOnlyList<SpatialProvider> GetSpatialProviders(string deviceId) =>
        new[] { new SpatialProvider(Guid.Empty, "Off") };

    private void Record(string key, string call)
    {
        Calls.Add(call);
        if (FailOn.Contains(key))
            throw new InvalidOperationException($"Simulated failure for {key}.");
    }
}
