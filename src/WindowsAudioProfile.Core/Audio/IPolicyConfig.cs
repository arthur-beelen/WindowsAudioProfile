using System.Runtime.InteropServices;
using WindowsAudioProfile.Core.Profiles;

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
/// that the methods appear in the exact vtable order below. Methods without parameters are
/// placeholders that hold a slot; they must never be called.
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

    [PreserveSig] int GetPropertyValue();

    /// <summary>
    /// Writes an endpoint property through the audio service, which stores it and tells running
    /// programs. <paramref name="isFxStore"/> selects the effects store instead of the main one.
    /// Returns an HRESULT (0 = success).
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
/// Minimal PROPVARIANT that can only hold a 32-bit number, which is all we write. The layout
/// matches the native 64-bit struct: 24 bytes, with the value starting at offset 8.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    private const ushort VT_UI4 = 19;

    [FieldOffset(0)] private ushort _type;
    [FieldOffset(8)] private uint _uint32;

    public static PropVariant FromUInt32(uint value) => new() { _type = VT_UI4, _uint32 = value };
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

    /// <summary>
    /// The ways to describe a PCM format to a device, most common first. Two things vary:
    /// 24-bit audio is stored either in 3 bytes or padded to 4 (common on Realtek and HDMI), and
    /// 5.1 has its surround speakers either at the back or at the sides.
    /// </summary>
    public static IEnumerable<WaveFormatExtensible> PcmCandidates(FormatSetting format)
    {
        int[] containers = format.BitDepth == 24 ? new[] { 24, 32 } : new[] { format.BitDepth };
        uint[] channelMasks = format.Channels switch
        {
            2 => new uint[] { 0x3 },         // front left + right
            6 => new uint[] { 0x3F, 0x60F }, // 5.1 back, 5.1 side
            8 => new uint[] { 0x63F },       // 7.1
            _ => new uint[] { 0 },
        };
        return from mask in channelMasks
               from container in containers
               select CreatePcm(format, container, mask);
    }

    private static WaveFormatExtensible CreatePcm(FormatSetting format, int containerBits, uint channelMask)
    {
        ushort blockAlign = (ushort)(format.Channels * (containerBits / 8));
        return new WaveFormatExtensible
        {
            wFormatTag = WAVE_FORMAT_EXTENSIBLE,
            nChannels = (ushort)format.Channels,
            nSamplesPerSec = (uint)format.SampleRate,
            nAvgBytesPerSec = (uint)(format.SampleRate * blockAlign),
            nBlockAlign = blockAlign,
            wBitsPerSample = (ushort)containerBits,
            cbSize = 22,
            wValidBitsPerSample = (ushort)format.BitDepth,
            dwChannelMask = channelMask,
            SubFormat = SubTypePcm,
        };
    }

    /// <summary>
    /// Reads sample rate, bit depth and channels from a serialized format, or null if it's too
    /// short. The bit depth is the real one (what Windows shows), not the padded storage size.
    /// </summary>
    public static FormatSetting? ReadSetting(ReadOnlySpan<byte> format)
    {
        if (format.Length < 16)
            return null;

        int bitDepth = BitConverter.ToUInt16(format[14..]);
        bool isExtensible = BitConverter.ToUInt16(format) == WAVE_FORMAT_EXTENSIBLE && format.Length >= 20;
        if (isExtensible && BitConverter.ToUInt16(format[18..]) is > 0 and var validBits)
            bitDepth = validBits;
        return new FormatSetting((int)BitConverter.ToUInt32(format[4..]), bitDepth, BitConverter.ToUInt16(format[2..]));
    }
}
