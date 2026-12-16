using System.Runtime.InteropServices;
using WindowsAudioProfile.Core.Audio;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.Tests;

public class WaveFormatTests
{
    private static byte[] Serialize(WaveFormatExtensible format)
    {
        byte[] bytes = new byte[Marshal.SizeOf<WaveFormatExtensible>()];
        MemoryMarshal.Write(bytes, in format);
        return bytes;
    }

    // Padded 24-bit and both 5.1 layouts must all read back as the format that was asked for.
    [Theory]
    [InlineData(48000, 16, 2, 1)]
    [InlineData(48000, 24, 2, 2)]
    [InlineData(44100, 32, 2, 1)]
    [InlineData(48000, 24, 6, 4)]
    [InlineData(48000, 16, 8, 1)]
    public void PcmCandidates_AllReadBackAsTheRequestedFormat(int rate, int bits, int channels, int count)
    {
        var wanted = new FormatSetting(rate, bits, channels);
        var candidates = WaveFormatExtensible.PcmCandidates(wanted).ToList();

        Assert.Equal(count, candidates.Count);
        Assert.All(candidates, c => Assert.Equal(wanted, WaveFormatExtensible.ReadSetting(Serialize(c))));
    }

    [Fact]
    public void ReadSetting_TooShort_ReturnsNull() =>
        Assert.Null(WaveFormatExtensible.ReadSetting(new byte[10]));
}
