using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Tests;

public class ActiveProfileMatcherTests
{
    [Fact]
    public void IsActive_AllEnabledSettingsMatch_ReturnsTrue()
    {
        var audio = new FakeAudioController
        {
            DefaultDeviceId = "default-device",
            VolumeValue = 40,
            FormatValue = new FormatSetting(48000, 24, 2),
            EnhancementsValue = true,
        };
        var profile = new AudioProfile
        {
            Volume = new VolumeSetting(40),
            Format = new FormatSetting(48000, 24, 2),
            Enhancements = new EnhancementsSetting(true),
        };

        Assert.True(ActiveProfileMatcher.IsActive(profile, audio));
    }

    [Fact]
    public void IsActive_OneSettingDiffers_ReturnsFalse()
    {
        var audio = new FakeAudioController { VolumeValue = 30 };
        var profile = new AudioProfile { Volume = new VolumeSetting(40) };

        Assert.False(ActiveProfileMatcher.IsActive(profile, audio));
    }

    [Fact]
    public void IsActive_NoEnabledSettings_ReturnsFalse()
    {
        var audio = new FakeAudioController();
        var profile = new AudioProfile { Name = "Empty" };

        Assert.False(ActiveProfileMatcher.IsActive(profile, audio));
    }

    [Theory]
    [InlineData(41, true)]   // within the ±1 tolerance
    [InlineData(42, false)]  // outside the tolerance
    public void IsActive_VolumeTolerance(int currentVolume, bool expectedActive)
    {
        var audio = new FakeAudioController { VolumeValue = currentVolume };
        var profile = new AudioProfile { Volume = new VolumeSetting(40) };

        Assert.Equal(expectedActive, ActiveProfileMatcher.IsActive(profile, audio));
    }

    [Fact]
    public void IsActive_DeviceMismatch_ReturnsFalse()
    {
        var audio = new FakeAudioController { DefaultDeviceId = "other-device" };
        var profile = new AudioProfile { Device = new DeviceSetting("wanted-device", "Wanted") };

        Assert.False(ActiveProfileMatcher.IsActive(profile, audio));
    }

    [Fact]
    public void IsActive_SpatialMatch_ReturnsTrue()
    {
        Guid clsid = Guid.NewGuid();
        var audio = new FakeAudioController { SpatialValue = clsid };
        var profile = new AudioProfile { Spatial = new SpatialAudioSetting(clsid, "DTS Headphone:X") };

        Assert.True(ActiveProfileMatcher.IsActive(profile, audio));
    }

    [Fact]
    public void FindActive_ReturnsFirstMatchingProfile()
    {
        var audio = new FakeAudioController { VolumeValue = 40 };
        var noMatch = new AudioProfile { Name = "No", Volume = new VolumeSetting(10) };
        var match = new AudioProfile { Name = "Yes", Volume = new VolumeSetting(40) };

        AudioProfile? found = ActiveProfileMatcher.FindActive(new[] { noMatch, match }, audio);

        Assert.Equal("Yes", found?.Name);
    }
}
