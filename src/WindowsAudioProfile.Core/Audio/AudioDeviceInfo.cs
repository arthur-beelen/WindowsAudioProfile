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
/// <param name="Name">Friendly name shown in the dropdown.</param>
public sealed record SpatialProvider(Guid Clsid, string Name)
{
    // Shown if any UI path falls back to ToString() instead of the Name member.
    public override string ToString() => Name;
}
