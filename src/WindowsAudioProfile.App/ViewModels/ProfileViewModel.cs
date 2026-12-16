using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using WindowsAudioProfile.Core.Audio;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.App.ViewModels;

/// <summary>
/// Editable view of a single <see cref="AudioProfile"/>. Each setting has an "Enable…"
/// flag; <see cref="ToModel"/> turns an enabled setting into a value and a disabled one
/// into <c>null</c> ("don't touch this setting").
/// </summary>
public partial class ProfileViewModel : ObservableObject
{
    private readonly Guid _id;
    private readonly IAudioController _audio;
    private SpatialProvider _wantedSpatial = SpatialProvider.Off; // the saved or last chosen provider

    /// <summary>Devices offered in the device dropdown (shared from the parent view-model).</summary>
    public IReadOnlyList<AudioDeviceInfo> AvailableDevices { get; }

    // --- Option lists shown in combo boxes ---
    public ObservableCollection<int?> AvailableHotkeys { get; } = new();
    public IReadOnlyList<int> SampleRateOptions { get; } = new[] { 44100, 48000, 88200, 96000, 192000 };
    public IReadOnlyList<int> BitDepthOptions { get; } = new[] { 16, 24, 32 };
    public IReadOnlyList<int> ChannelOptions { get; } = new[] { 2, 6, 8 };

    /// <summary>
    /// Spatial providers for the currently selected device: Off, the available ones, and the
    /// profile's own provider even when it isn't available.
    /// </summary>
    public ObservableCollection<SpatialProvider> SpatialProviders { get; } = new();

    [ObservableProperty] private string _name = "New Profile";
    [ObservableProperty] private int? _hotkeyDigit;

    [ObservableProperty] private bool _enableDevice;
    [ObservableProperty] private AudioDeviceInfo? _selectedDevice;

    [ObservableProperty] private bool _enableVolume;
    [ObservableProperty] private int _volumePercent = 50;

    [ObservableProperty] private bool _enableFormat;
    [ObservableProperty] private int _sampleRate = 48000;
    [ObservableProperty] private int _bitDepth = 24;
    [ObservableProperty] private int _channels = 2;

    [ObservableProperty] private bool _enableEnhancements;
    [ObservableProperty] private bool _enhancementsEnabled;

    [ObservableProperty] private bool _enableSpatial;
    [ObservableProperty] private SpatialProvider? _selectedSpatialProvider;

    /// <summary>True when every enabled setting of this profile matches the live system.</summary>
    [ObservableProperty] private bool _isActive;

    /// <summary>Badge text for the profile list: the numpad digit, or "" when no hotkey is bound.</summary>
    public string HotkeyLabel => HotkeyDigit?.ToString() ?? "";

    public ProfileViewModel(AudioProfile profile, IReadOnlyList<AudioDeviceInfo> availableDevices, IAudioController audio)
    {
        AvailableDevices = availableDevices;
        _audio = audio;
        _id = profile.Id;
        _name = profile.Name;
        _hotkeyDigit = profile.HotkeyDigit;

        if (profile.Device is { } device)
        {
            _enableDevice = true;
            _selectedDevice = availableDevices.FirstOrDefault(d => d.Id == device.DeviceId);
        }
        if (profile.Volume is { } volume)
        {
            _enableVolume = true;
            _volumePercent = volume.Percent;
        }
        if (profile.Format is { } format)
        {
            _enableFormat = true;
            _sampleRate = format.SampleRate;
            _bitDepth = format.BitDepth;
            _channels = format.Channels;
        }
        if (profile.Enhancements is { } enhancements)
        {
            _enableEnhancements = true;
            _enhancementsEnabled = enhancements.Enabled;
        }
        if (profile.Spatial is { } spatial)
        {
            _enableSpatial = true;
            _wantedSpatial = new SpatialProvider(spatial.Clsid, spatial.ProviderName);
        }

        LoadSpatialProviders();
    }

    /// <summary>When the target device changes, reload the spatial providers offered for it.</summary>
    partial void OnSelectedDeviceChanged(AudioDeviceInfo? value)
    {
        _wantedSpatial = SelectedSpatialProvider ?? _wantedSpatial;
        LoadSpatialProviders();
    }

    /// <summary>Keep the list badge in sync when the assigned hotkey digit changes.</summary>
    partial void OnHotkeyDigitChanged(int? value) => OnPropertyChanged(nameof(HotkeyLabel));

    private void LoadSpatialProviders()
    {
        string? deviceId = SelectedDevice?.Id ?? AvailableDevices.FirstOrDefault(d => d.IsDefault)?.Id;

        IReadOnlyList<SpatialProvider> providers;
        try
        {
            providers = deviceId is not null
                ? _audio.GetSpatialProviders(deviceId)
                : new[] { SpatialProvider.Off };
        }
        catch
        {
            providers = new[] { SpatialProvider.Off };
        }

        SpatialProviders.Clear();
        foreach (SpatialProvider provider in providers)
            SpatialProviders.Add(provider);

        // Keep showing the profile's provider when it isn't available (not installed, license
        // expired, other device), so that pressing Save doesn't silently replace it with Off.
        SpatialProvider? selected = SpatialProviders.FirstOrDefault(p => p.Clsid == _wantedSpatial.Clsid);
        if (selected is null)
        {
            selected = _wantedSpatial with { IsAvailable = false };
            SpatialProviders.Add(selected);
        }
        SelectedSpatialProvider = selected;
    }

    /// <summary>Builds the model. Disabled settings become null so applying skips them.</summary>
    public AudioProfile ToModel() => new()
    {
        Id = _id,
        Name = Name,
        HotkeyDigit = HotkeyDigit,
        Device = EnableDevice && SelectedDevice is not null
            ? new DeviceSetting(SelectedDevice.Id, SelectedDevice.Name)
            : null,
        Volume = EnableVolume ? new VolumeSetting(VolumePercent) : null,
        Format = EnableFormat ? new FormatSetting(SampleRate, BitDepth, Channels) : null,
        Enhancements = EnableEnhancements ? new EnhancementsSetting(EnhancementsEnabled) : null,
        Spatial = EnableSpatial && SelectedSpatialProvider is not null
            ? new SpatialAudioSetting(SelectedSpatialProvider.Clsid, SelectedSpatialProvider.Name)
            : null,
    };
}
