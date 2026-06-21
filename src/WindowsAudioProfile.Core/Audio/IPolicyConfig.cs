using System.Runtime.InteropServices;

namespace WindowsAudioProfile.Core.Audio;

/// <summary>Audio device role (Console/Multimedia/Communications). Switching all three = "make default".</summary>
internal enum ERole
{
    Console = 0,
    Multimedia = 1,
    Communications = 2,
}

/// <summary>
/// Undocumented COM interface used by the Sound control panel to change the default
/// playback device. There is no public API for this; the only contract that matters is
/// that the methods appear in the exact vtable order below. We only call
/// <see cref="SetDefaultEndpoint"/>; the earlier slots are placeholders to preserve order.
/// </summary>
[ComImport]
[Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    // --- Placeholders: never called, declared only to hold their vtable positions. ---
    [PreserveSig] int GetMixFormat();
    [PreserveSig] int GetDeviceFormat();
    [PreserveSig] int ResetDeviceFormat();

    /// <summary>
    /// Sets the device's shared-mode format (the Sound control panel "Default Format")
    /// and applies it live. We pass the same WAVEFORMATEXTENSIBLE pointer for both the
    /// endpoint and mix format. Returns an HRESULT (0 = success).
    /// </summary>
    [PreserveSig]
    int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr endpointFormat, IntPtr mixFormat);

    [PreserveSig] int GetProcessingPeriod();
    [PreserveSig] int SetProcessingPeriod();
    [PreserveSig] int GetShareMode();
    [PreserveSig] int SetShareMode();

    /// <summary>
    /// Reads an endpoint property (PROPVARIANT). <paramref name="isFxStore"/> selects the FX
    /// (effects) property store vs the main store. Used to read-modify-write spatial audio.
    /// </summary>
    [PreserveSig]
    int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId,
        [MarshalAs(UnmanagedType.Bool)] bool isFxStore, ref PropertyKey key, out PropVariant value);

    /// <summary>
    /// Writes an endpoint property through the audio service, which applies it live (this is
    /// how the Sound control panel / quick-settings change spatial sound without a restart).
    /// </summary>
    [PreserveSig]
    int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId,
        [MarshalAs(UnmanagedType.Bool)] bool isFxStore, ref PropertyKey key, ref PropVariant value);

    /// <summary>Sets the default endpoint for a given role. Returns an HRESULT (0 = success).</summary>
    [PreserveSig]
    int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);

    [PreserveSig] int SetEndpointVisibility();
}

/// <summary>
/// The concrete COM class that implements <see cref="IPolicyConfig"/>. We ask Windows to
/// create one of these (via its CLSID) and then call through the interface above.
/// </summary>
[ComImport]
[Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
internal class PolicyConfigClient
{
}

/// <summary>Identifies a single endpoint property: a property-set GUID plus an index.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;

    public PropertyKey(Guid formatId, uint propertyId)
    {
        FormatId = formatId;
        PropertyId = propertyId;
    }
}

/// <summary>
/// Minimal PROPVARIANT for the VT_BLOB values the audio property store uses. Explicit
/// layout matches the native 64-bit struct: the union starts at offset 8, where a BLOB is
/// {ULONG cbSize @8, BYTE* pBlobData @16}.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort Vt;
    [FieldOffset(8)] public uint BlobSize;     // BLOB.cbSize
    [FieldOffset(16)] public IntPtr BlobData;

    public const ushort VT_BLOB = 65;
}

internal static class Ole32
{
    /// <summary>Frees the contents of a PROPVARIANT (the blob buffer owned by COM).</summary>
    [DllImport("ole32.dll")]
    public static extern int PropVariantClear(ref PropVariant pvar);
}

/// <summary>
/// Native WAVEFORMATEXTENSIBLE describing a PCM audio format. Pack=2 matches the C struct
/// layout Windows expects. cbSize must be 22 to mark it as "extensible".
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct WaveFormatExtensible
{
    public ushort wFormatTag;
    public ushort nChannels;
    public uint nSamplesPerSec;
    public uint nAvgBytesPerSec;
    public ushort nBlockAlign;
    public ushort wBitsPerSample;
    public ushort cbSize;
    public ushort wValidBitsPerSample;
    public uint dwChannelMask;
    public Guid SubFormat;

    public const ushort WAVE_FORMAT_EXTENSIBLE = 0xFFFE;

    /// <summary>KSDATAFORMAT_SUBTYPE_PCM — integer PCM, which is what the "Default Format" dropdown uses.</summary>
    public static readonly Guid SubTypePcm = new("00000001-0000-0010-8000-00aa00389b71");

    /// <summary>Builds a standard PCM extensible format from sample rate, bit depth and channel count.</summary>
    public static WaveFormatExtensible CreatePcm(int sampleRate, int bitDepth, int channels)
    {
        ushort blockAlign = (ushort)(channels * (bitDepth / 8));
        return new WaveFormatExtensible
        {
            wFormatTag = WAVE_FORMAT_EXTENSIBLE,
            nChannels = (ushort)channels,
            nSamplesPerSec = (uint)sampleRate,
            nAvgBytesPerSec = (uint)(sampleRate * blockAlign),
            nBlockAlign = blockAlign,
            wBitsPerSample = (ushort)bitDepth,
            cbSize = 22,
            wValidBitsPerSample = (ushort)bitDepth,
            dwChannelMask = ChannelMask(channels),
            SubFormat = SubTypePcm,
        };
    }

    private static uint ChannelMask(int channels) => channels switch
    {
        2 => 0x3,    // front left + right
        6 => 0x3F,   // 5.1
        8 => 0x63F,  // 7.1
        _ => 0,
    };
}
