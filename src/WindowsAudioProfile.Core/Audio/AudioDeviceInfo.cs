namespace WindowsAudioProfile.Core.Audio;

/// <summary>A playback (render) device, as shown to the user in the GUI dropdown.</summary>
/// <param name="Id">Core Audio endpoint id; stable, used to target the device.</param>
/// <param name="Name">Friendly name, e.g. "Speakers (Realtek Audio)".</param>
/// <param name="IsDefault">True if this is currently the system default output.</param>
public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault)
{
    public override string ToString() => Name;
}

/// <summary>A spatial sound provider available for a device (e.g. "Windows Sonic for Headphones").</summary>
/// <param name="Clsid">The provider's CLSID; <see cref="Guid.Empty"/> means "Off".</param>
/// <param name="Name">Friendly name, as Windows shows it.</param>
/// <param name="IsAvailable">False if it isn't installed or activated for the device.</param>
public sealed record SpatialProvider(Guid Clsid, string Name, bool IsAvailable = true)
{
    public static SpatialProvider Off { get; } = new(Guid.Empty, "Off");

    // This is the text shown in the dropdown.
    public override string ToString() => IsAvailable ? Name : $"{Name} (not available)";
}
