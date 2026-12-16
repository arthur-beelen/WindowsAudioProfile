using Microsoft.Win32;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Windows.Media.Devices;

// Diagnostic for the PUBLIC WinRT spatial-sound API (Windows.Media.Audio, Windows 10 1809+).
//
//   SpatialApiProbe list                 -> every render device: supported / active / default format
//   SpatialApiProbe watch                -> print ConfigurationChanged events until Enter
//   SpatialApiProbe set <format> [index] -> set the format on the default device (or device #index
//                                           from 'list'), check it, then restore the original
//        <format> = sonic | atmos-hp | atmos-ht | atmos-spk | dts-hp | dtsx-ultra | dtsx-ht | off
//
// Add --log <file> to also write the output to a file (useful when run elevated).
//
// A "Succeeded" status is not proof. When a format is really activated, the audio engine rewrites
// two parameter blobs in the registry so they contain the provider's CLSID; 'set' checks for that.

string? logPath = null;
var rest = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--log" && i + 1 < args.Length) logPath = args[++i];
    else rest.Add(args[i]);
}

void Out(string line = "")
{
    Console.WriteLine(line);
    if (logPath is not null) File.AppendAllText(logPath, line + Environment.NewLine);
}

var formats = new (string Key, string Name, string Subtype)[]
{
    ("sonic",      "Windows Sonic for Headphones", SpatialAudioFormatSubtype.WindowsSonic),
    ("atmos-hp",   "Dolby Atmos for Headphones",   SpatialAudioFormatSubtype.DolbyAtmosForHeadphones),
    ("atmos-ht",   "Dolby Atmos for Home Theater", SpatialAudioFormatSubtype.DolbyAtmosForHomeTheater),
    ("atmos-spk",  "Dolby Atmos for Speakers",     SpatialAudioFormatSubtype.DolbyAtmosForSpeakers),
    ("dts-hp",     "DTS Headphone:X",              SpatialAudioFormatSubtype.DTSHeadphoneX),
    ("dtsx-ultra", "DTS:X Ultra",                  SpatialAudioFormatSubtype.DTSXUltra),
    ("dtsx-ht",    "DTS:X for Home Theater",       "{10201B4A-3322-4967-BF40-2CAA9BAFCA44}"), // constant is newer than the 19041 SDK
};
string off = Guid.Empty.ToString("B");

string NameOf(string? subtype)
{
    if (string.IsNullOrEmpty(subtype)) return "(empty)";
    foreach (var f in formats)
        if (string.Equals(f.Subtype, subtype, StringComparison.OrdinalIgnoreCase)) return f.Name;
    return Guid.TryParse(subtype, out Guid g) && g == Guid.Empty ? "Off" : $"unknown {subtype}";
}

// Describes the engine's parameter blobs: which known provider CLSID each one contains.
void DumpEngineBlobs(string deviceId)
{
    string id = deviceId.Split('#')[2]; // {0.0.0.00000000}.{endpoint-guid}
    string endpoint = id[(id.LastIndexOf(".{", StringComparison.Ordinal) + 1)..];
    using RegistryKey? props = Registry.LocalMachine.OpenSubKey(
        $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{endpoint}\Properties");
    foreach (string name in new[]
             { "{908dba32-edff-4c28-8e45-c918561f6748},2", "{fd8a7b27-0b18-4025-ab1c-bdd6b32e1604},2" })
    {
        if (props?.GetValue(name) is not byte[] blob) { Out($"    engine {name[..9]}: (no value)"); continue; }
        string found = string.Join(", ", formats
            .Where(f => blob.AsSpan().IndexOf(Guid.Parse(f.Subtype).ToByteArray()) >= 0).Select(f => f.Name));
        Out($"    engine {name[..9]}: {blob.Length} bytes, contains {(found.Length > 0 ? found : "no known provider")}");
    }
}

void DumpState(string label, string deviceId)
{
    var cfg = SpatialAudioDeviceConfiguration.GetForDeviceId(deviceId);
    Out($"  {label}: active={NameOf(cfg.ActiveSpatialAudioFormat)}, default={NameOf(cfg.DefaultSpatialAudioFormat)}");
    DumpEngineBlobs(deviceId);
}

async Task<bool> TrySet(string deviceId, string subtype)
{
    try
    {
        var cfg = SpatialAudioDeviceConfiguration.GetForDeviceId(deviceId);
        SetDefaultSpatialAudioFormatResult result = await cfg.SetDefaultSpatialAudioFormatAsync(subtype);
        Out($"  Set('{subtype}') -> {result.Status}");
        return result.Status == SetDefaultSpatialAudioFormatStatus.Succeeded;
    }
    catch (Exception ex)
    {
        Out($"  Set('{subtype}') threw {ex.GetType().Name}: 0x{ex.HResult:X8} {ex.Message}");
        return false;
    }
}

DeviceInformationCollection devices =
    await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
string defaultId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);

switch (rest.Count > 0 ? rest[0].ToLowerInvariant() : "list")
{
    case "list":
        for (int i = 0; i < devices.Count; i++)
        {
            DeviceInformation d = devices[i];
            var cfg = SpatialAudioDeviceConfiguration.GetForDeviceId(d.Id);
            Out($"[{i}] {d.Name}{(d.Id == defaultId ? "  [DEFAULT]" : "")}");
            Out($"  id: {d.Id}");
            Out($"  supported: {cfg.IsSpatialAudioSupported}");
            DumpState("state", d.Id);
            foreach (var f in formats)
                Out($"    {(cfg.IsSpatialAudioFormatSupported(f.Subtype) ? "yes" : " no")}  {f.Name}");
            Out();
        }
        return 0;

    case "watch":
        var watched = new List<SpatialAudioDeviceConfiguration>(); // keeps the event sources alive
        foreach (DeviceInformation d in devices)
        {
            var cfg = SpatialAudioDeviceConfiguration.GetForDeviceId(d.Id);
            string name = d.Name;
            cfg.ConfigurationChanged += (s, _) => Out(
                $"{DateTime.Now:HH:mm:ss.fff} {name}: active={NameOf(s.ActiveSpatialAudioFormat)} default={NameOf(s.DefaultSpatialAudioFormat)}");
            watched.Add(cfg);
        }
        Out($"Watching {watched.Count} device(s). Change spatial sound in Windows now. Enter to quit.");
        Console.ReadLine();
        return 0;

    case "set":
        string key = rest.Count > 1 ? rest[1].ToLowerInvariant() : "";
        string? target = key == "off" ? off : formats.FirstOrDefault(f => f.Key == key).Subtype;
        if (target is null) { Out("Usage: set sonic|atmos-hp|atmos-ht|atmos-spk|dts-hp|dtsx-ultra|dtsx-ht|off [index]"); return 1; }
        string device = rest.Count > 2 ? devices[int.Parse(rest[2])].Id : defaultId;

        Out($"=== set {key} (elevated: {Environment.IsPrivilegedProcess}) {device}");
        string original = SpatialAudioDeviceConfiguration.GetForDeviceId(device).DefaultSpatialAudioFormat;
        DumpState("before", device);

        bool ok = await TrySet(device, target);
        if (!ok && key == "off") ok = await TrySet(device, "");
        await Task.Delay(1500);
        DumpState("after", device);

        string now = SpatialAudioDeviceConfiguration.GetForDeviceId(device).DefaultSpatialAudioFormat;
        if (!string.Equals(now, original, StringComparison.OrdinalIgnoreCase))
        {
            Out($"  restoring {NameOf(original)}");
            await TrySet(device, original);
            await Task.Delay(1500);
            DumpState("restored", device);
        }
        return ok ? 0 : 2;

    default:
        Out("Commands: list | watch | set <format> [index]   (optional: --log <file>)");
        return 1;
}
