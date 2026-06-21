using System.IO;
using System.Linq;
using WindowsAudioProfile.Core.Config;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Tests;

public class ConfigStoreTests
{
    [Fact]
    public void SaveThenLoad_RoundTripsAllProfileSettings()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wap-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            var original = new AppConfig
            {
                StartWithWindows = true,
                Profiles =
                {
                    new AudioProfile
                    {
                        Name = "Headphones",
                        HotkeyDigit = 1,
                        Device = new DeviceSetting("dev-id", "My Headphones"),
                        Volume = new VolumeSetting(35),
                        Format = new FormatSetting(96000, 24, 2),
                        Enhancements = new EnhancementsSetting(false),
                        Spatial = new SpatialAudioSetting(new Guid("1459AC38-3875-49BF-BB59-0FE80F4D395D"), "Dolby Atmos for Headphones"),
                    },
                },
            };

            store.Save(original);
            AppConfig loaded = store.Load();

            Assert.True(loaded.StartWithWindows);
            AudioProfile profile = Assert.Single(loaded.Profiles);
            Assert.Equal("Headphones", profile.Name);
            Assert.Equal(1, profile.HotkeyDigit);
            // Sub-settings are records, so value-equality verifies the whole round-trip.
            Assert.Equal(new DeviceSetting("dev-id", "My Headphones"), profile.Device);
            Assert.Equal(new VolumeSetting(35), profile.Volume);
            Assert.Equal(new FormatSetting(96000, 24, 2), profile.Format);
            Assert.Equal(new EnhancementsSetting(false), profile.Enhancements);
            Assert.Equal(new SpatialAudioSetting(new Guid("1459AC38-3875-49BF-BB59-0FE80F4D395D"), "Dolby Atmos for Headphones"), profile.Spatial);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsEmptyConfig()
    {
        var store = new ConfigStore(Path.Combine(Path.GetTempPath(), $"wap-missing-{Guid.NewGuid():N}.json"));
        AppConfig config = store.Load();
        Assert.Empty(config.Profiles);
    }

    [Fact]
    public void NullSetting_IsOmittedAndStaysNull()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wap-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            // Only volume enabled; the other settings are null ("don't touch").
            store.Save(new AppConfig { Profiles = { new AudioProfile { Volume = new VolumeSetting(10) } } });

            AudioProfile profile = store.Load().Profiles.Single();
            Assert.NotNull(profile.Volume);
            Assert.Null(profile.Device);
            Assert.Null(profile.Format);
            Assert.Null(profile.Enhancements);
            Assert.Null(profile.Spatial);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
