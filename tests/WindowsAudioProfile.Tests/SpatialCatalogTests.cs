using System.Text;
using WindowsAudioProfile.Core.Audio;

namespace WindowsAudioProfile.Tests;

public class SpatialCatalogTests
{
    // Stands in for a provider that didn't exist when the app was written.
    private static readonly Guid FutureProvider = new("11111111-2222-4333-8444-555555555555");
    private static readonly Guid Sonic = new("B53D940C-B846-4831-9F76-D102B9B725A0");

    private static byte[] Record(string name, Guid clsid, uint available, int clsidOffset = 776, int length = 842)
    {
        byte[] record = new byte[length];
        Encoding.Unicode.GetBytes(name).CopyTo(record, 8);
        clsid.ToByteArray().CopyTo(record, clsidOffset);
        if (length >= clsidOffset + 20)
            BitConverter.GetBytes(available).CopyTo(record, clsidOffset + 16);
        return record;
    }

    [Fact]
    public void Parse_ReadsProviderTheAppHasNeverHeardOf() =>
        Assert.Equal(new SpatialProvider(FutureProvider, "Future Audio 3D"),
            SpatialCatalog.Parse(Record("Future Audio 3D", FutureProvider, 1), id => id == FutureProvider));

    [Fact]
    public void Parse_MarksUnactivatedProviderUnavailable() =>
        Assert.False(SpatialCatalog.Parse(Record("Dolby", FutureProvider, 0), id => id == FutureProvider)!.IsAvailable);

    [Theory]
    [InlineData(700)]
    [InlineData(800)]
    public void Parse_FindsIdAndFlagWhenLayoutShifts(int offset)
    {
        SpatialProvider? provider = SpatialCatalog.Parse(
            Record("Shifted", FutureProvider, 0, offset), id => id == FutureProvider);
        Assert.Equal(new SpatialProvider(FutureProvider, "Shifted", IsAvailable: false), provider);
    }

    [Fact]
    public void Parse_AssumesAvailableWhenFlagIsMissing() =>
        Assert.True(SpatialCatalog.Parse(
            Record("Short", FutureProvider, 0, length: 792), id => id == FutureProvider)!.IsAvailable);

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(842)]
    public void Parse_ReturnsNullWithoutASupportedId(int length) =>
        Assert.Null(SpatialCatalog.Parse(new byte[length], _ => true));

    [Fact]
    public void BuildProviderList_PutsOffFirstAndHidesUnavailable()
    {
        byte[][] catalog = { Record("Sonic", Sonic, 1), Record("Future", FutureProvider, 0) };
        Assert.Equal(new[] { SpatialProvider.Off, new(Sonic, "Sonic") },
            SpatialAudio.BuildProviderList(catalog, id => id == Sonic || id == FutureProvider));
    }

    [Fact]
    public void BuildProviderList_FallsBackToKnownFormatsWhenCatalogIsUnreadable() =>
        Assert.Equal(new[] { "Off", "Windows Sonic for Headphones" },
            SpatialAudio.BuildProviderList(new[] { new byte[20] }, id => id == Sonic).Select(p => p.Name));
}
