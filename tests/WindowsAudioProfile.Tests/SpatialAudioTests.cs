using Windows.Media.Audio;
using WindowsAudioProfile.Core.Audio;

namespace WindowsAudioProfile.Tests;

public class SpatialAudioTests
{
    [Fact]
    public void ToWinRtDeviceId_WrapsCoreAudioIdInRenderInterfacePath()
    {
        Assert.Equal(
            @"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{310ee004-1659-47a3-9341-0424b8fef63f}#{e6327cad-dcec-4949-ae8a-991e976a79d2}",
            SpatialAudio.ToWinRtDeviceId("{0.0.0.00000000}.{310ee004-1659-47a3-9341-0424b8fef63f}"));
    }

    // Saved profiles store provider CLSIDs, so these must stay equal to Windows' format ids.
    [Fact]
    public void ToSubtype_MatchesWindowsFormatIds()
    {
        Assert.Equal(SpatialAudioFormatSubtype.WindowsSonic,
            SpatialAudio.ToSubtype(new Guid("B53D940C-B846-4831-9F76-D102B9B725A0")), ignoreCase: true);
        Assert.Equal(SpatialAudioFormatSubtype.DTSHeadphoneX,
            SpatialAudio.ToSubtype(new Guid("4444ACB0-8DC0-4C2C-A0D8-2C76DB470F86")), ignoreCase: true);
        Assert.Equal(SpatialAudioFormatSubtype.DolbyAtmosForHeadphones,
            SpatialAudio.ToSubtype(new Guid("1459AC38-3875-49BF-BB59-0FE80F4D395D")), ignoreCase: true);
    }

    [Fact]
    public void ToSubtype_OffIsAllZeroGuid() =>
        Assert.Equal("{00000000-0000-0000-0000-000000000000}", SpatialAudio.ToSubtype(Guid.Empty));
}
