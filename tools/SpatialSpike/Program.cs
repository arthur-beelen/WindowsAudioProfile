using System.Linq;
using Microsoft.Win32;
using WindowsAudioProfile.Core.Audio;

// Diagnostic for spatial activation. Usage:
//   SpatialSpike snap         -> dump all small Properties values (no changes)
//   SpatialSpike appdts       -> app SetSpatial(DTS), then dump
//   SpatialSpike appoff       -> app SetSpatial(Off), then dump
//   SpatialSpike appsonic     -> app SetSpatial(Windows Sonic), then dump
const string Root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";

string action = args.Length > 0 ? args[0].ToLowerInvariant() : "snap";

string logPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wap-build", $"snap-{action}.txt");
var log = new System.Text.StringBuilder();
void Out(string s) { Console.WriteLine(s); log.AppendLine(s); }

static string Hex(byte[] b) => string.Join(" ", b.Select(x => x.ToString("X2")));
static string EndpointGuid(string id) { int i = id.LastIndexOf(".{", StringComparison.Ordinal); return i >= 0 ? id[(i + 1)..] : id; }

void DumpProps(string ep, string when)
{
    Out($"--- {when} ---");
    using var k = Registry.LocalMachine.OpenSubKey($@"{Root}\{ep}\Properties", false);
    if (k is null) { Out("  (no Properties key)"); return; }
    foreach (string name in k.GetValueNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
    {
        object? v = k.GetValue(name);
        if (v is byte[] b)
        {
            // Skip the giant catalog records (842 bytes) and format blob; show the small state values.
            if (b.Length <= 64)
                Out($"  {name} [{b.Length}] = {Hex(b)}");
            else
                Out($"  {name} [{b.Length}] = (large blob, omitted)");
        }
        else
        {
            Out($"  {name} = {v} ({v?.GetType().Name})");
        }
    }
}

var controller = new CoreAudioController();
string? dev = controller.GetDefaultDeviceId();
Out($"Default device: {dev}");
Out($"Action: {action}");
foreach (var d in controller.GetOutputDevices())
    Out($"  NAudio FriendlyName{(d.IsDefault ? " [DEFAULT]" : "")}: \"{d.Name}\"");

if (dev is not null)
{
    string ep = EndpointGuid(dev);
    var providers = controller.GetSpatialProviders(dev);
    foreach (var p in providers) Out($"  provider: {p.Name} = {p.Clsid}");

    DumpProps(ep, "BEFORE");

    Guid? target = action switch
    {
        "appdts" => providers.FirstOrDefault(p => p.Name.Contains("DTS Headphone"))?.Clsid
                    ?? providers.First(p => p.Clsid != Guid.Empty).Clsid,
        "appsonic" => providers.FirstOrDefault(p => p.Name.Contains("Sonic"))?.Clsid
                      ?? providers.First(p => p.Clsid != Guid.Empty).Clsid,
        "appoff" => Guid.Empty,
        _ => null,
    };

    if (target is { } clsid)
    {
        try { controller.SetSpatial(dev, clsid); Out($"SetSpatial({clsid}) -> OK"); }
        catch (Exception ex) { Out($"SetSpatial THREW: {ex.GetType().Name}: {ex.Message}"); }
        DumpProps(ep, "AFTER");
        Out($"GetSpatial() = {controller.GetSpatial(dev)}");
    }
}

File.WriteAllText(logPath, log.ToString());
Out($"(log: {logPath})");
