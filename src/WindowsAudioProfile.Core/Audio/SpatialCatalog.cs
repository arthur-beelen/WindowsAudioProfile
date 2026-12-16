using System.Text;

namespace WindowsAudioProfile.Core.Audio;

/// <summary>
/// Reads the records in which Windows lists the spatial sound providers known to a device (the
/// same list the Windows sound menu shows). There is no public API for provider names or for
/// whether a provider is activated, so this is needed next to the official one.
/// The layout is undocumented and could differ per Windows version. Therefore every id found is
/// checked with the official API, and searched for if it isn't at its usual place. Providers are
/// never matched against a fixed list, so ones that don't exist yet show up too.
/// </summary>
internal static class SpatialCatalog
{
    private const int NameOffset = 8;        // UTF-16, null-terminated
    private const int UsualClsidOffset = 776; // followed by a DWORD: 0 = not installed/activated
    private const int GuidSize = 16;

    /// <param name="record">The raw registry value.</param>
    /// <param name="isSupportedFormat">Asks Windows whether an id is a spatial format this device supports.</param>
    /// <returns>The provider, or null if the record contains none that the device supports.</returns>
    public static SpatialProvider? Parse(byte[] record, Func<Guid, bool> isSupportedFormat)
    {
        if (FindClsid(record, isSupportedFormat) is not { } offset)
            return null;

        Guid clsid = ReadGuid(record, offset);
        string name = ReadName(record);
        if (name.Length == 0)
            name = SpatialAudio.KnownFormats.FirstOrDefault(f => f.Clsid == clsid)?.Name ?? $"Unknown provider {clsid}";

        // If the flag is missing, assume available: Windows still refuses it when applied.
        int flagOffset = offset + GuidSize;
        bool available = record.Length < flagOffset + 4 || BitConverter.ToUInt32(record, flagOffset) != 0;
        return new SpatialProvider(clsid, name, available);
    }

    private static int? FindClsid(byte[] record, Func<Guid, bool> isSupportedFormat)
    {
        if (IsFormatAt(UsualClsidOffset))
            return UsualClsidOffset;

        for (int offset = NameOffset; offset + GuidSize <= record.Length; offset += 4)
        {
            if (IsFormatAt(offset))
                return offset;
        }
        return null;

        bool IsFormatAt(int offset) =>
            offset + GuidSize <= record.Length
            && ReadGuid(record, offset) is var candidate
            && candidate != Guid.Empty
            && isSupportedFormat(candidate);
    }

    private static Guid ReadGuid(byte[] record, int offset) => new(record.AsSpan(offset, GuidSize));

    private static string ReadName(byte[] record)
    {
        if (record.Length <= NameOffset)
            return "";
        string text = Encoding.Unicode.GetString(record, NameOffset, (record.Length - NameOffset) / 2 * 2);
        int end = text.IndexOf('\0');
        return (end >= 0 ? text[..end] : text).Trim();
    }
}
