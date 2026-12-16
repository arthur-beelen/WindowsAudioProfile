using System.Linq;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Tests;

public class ProfileApplierTests
{
    [Fact]
    public void Apply_InvokesOnlyEnabledSettings()
    {
        var audio = new FakeAudioController();
        var applier = new ProfileApplier(audio);

        // Only volume is enabled; everything else is null ("don't touch").
        var profile = new AudioProfile { Name = "VolumeOnly", Volume = new VolumeSetting(40) };

        ProfileApplyResult result = applier.Apply(profile);

        // The controller was asked to set volume (on the current default device) and nothing else.
        Assert.Equal(new[] { "volume:default-device:40" }, audio.Calls);
        Assert.Single(result.Results);
        Assert.True(result.AllSucceeded);
    }

    [Fact]
    public void Apply_OneFailingSetting_DoesNotStopOthers()
    {
        var audio = new FakeAudioController();
        audio.FailOn.Add("volume"); // make the volume call throw
        var applier = new ProfileApplier(audio);

        var profile = new AudioProfile
        {
            Name = "DeviceAndVolume",
            Device = new DeviceSetting("device-x", "Device X"),
            Volume = new VolumeSetting(70),
        };

        ProfileApplyResult result = applier.Apply(profile);

        // Both were attempted; device succeeded, volume failed, and the run completed.
        Assert.False(result.AllSucceeded);
        SettingResult device = result.Results.Single(r => r.Setting == "Output device");
        SettingResult volume = result.Results.Single(r => r.Setting == "Volume");
        Assert.True(device.Success);
        Assert.False(volume.Success);
    }

    [Fact]
    public void Apply_NoDefaultDevice_ReportsFailureInsteadOfCrashing()
    {
        var audio = new FakeAudioController { DefaultDeviceId = null };
        var applier = new ProfileApplier(audio);

        // Volume enabled but no device set and no system default available.
        var profile = new AudioProfile { Name = "NoDevice", Volume = new VolumeSetting(50) };

        ProfileApplyResult result = applier.Apply(profile);

        SettingResult volume = Assert.Single(result.Results);
        Assert.False(volume.Success);
        Assert.Empty(audio.Calls); // never attempted, because there was no target device
    }

    [Theory]
    [InlineData(96000, true, false)]  // Windows drops to 48 kHz for spatial audio: must be reported
    [InlineData(96000, false, true)]  // spatial Off leaves the format alone
    [InlineData(48000, true, true)]
    public void Apply_ReportsFormatThatSpatialAudioChanged(int sampleRate, bool spatialOn, bool formatSucceeds)
    {
        var audio = new FakeAudioController { FormatForcedBySpatial = new FormatSetting(48000, 24, 2) };
        var profile = new AudioProfile
        {
            Format = new FormatSetting(sampleRate, 24, 2),
            Spatial = new SpatialAudioSetting(spatialOn ? Guid.NewGuid() : Guid.Empty, "Provider"),
        };

        ProfileApplyResult result = new ProfileApplier(audio).Apply(profile);

        Assert.Equal(formatSucceeds, result.Results.Single(r => r.Setting == "Format").Success);
    }
}
