using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WindowsAudioProfile.App.Startup;
using WindowsAudioProfile.Core.Audio;
using WindowsAudioProfile.Core.Config;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.App.ViewModels;

/// <summary>
/// View-model for the settings window: the list of profiles, the selected one, the
/// available devices, and the Add / Remove / Save / Apply commands. Also keeps each
/// profile's hotkey list free of digits already used by another profile.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    // Numpad digits in the order we hand them out: 1-9 then 0 (the tenth slot).
    private static readonly int[] DigitOrder = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 0 };

    private readonly ConfigStore _store;
    private readonly AppConfig _config;
    private readonly IAudioController _audio;
    private readonly App _app;
    private bool _suppressHotkeyRefresh;

    public ObservableCollection<ProfileViewModel> Profiles { get; } = new();
    public IReadOnlyList<AudioDeviceInfo> AvailableDevices { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyNowCommand))]
    private ProfileViewModel? _selectedProfile;

    [ObservableProperty] private string _statusMessage = "";

    /// <summary>Two-way bound to the dark-mode toggle; applies and persists the theme live.</summary>
    [ObservableProperty] private bool _isDarkMode;

    /// <summary>Two-way bound to the "start with Windows (as admin)" toggle.</summary>
    [ObservableProperty] private bool _startWithWindows;

    public SettingsViewModel(ConfigStore store, AppConfig config, IAudioController audio, App app)
    {
        _store = store;
        _config = config;
        _audio = audio;
        _app = app;

        // Assign the backing field directly so this does not trigger a save during construction.
        _isDarkMode = config.IsDarkMode;

        // The scheduled task is the source of truth for auto-start; reflect its real state.
        _startWithWindows = StartupManager.IsEnabled();
        _config.StartWithWindows = _startWithWindows;

        AvailableDevices = audio.GetOutputDevices();

        foreach (AudioProfile profile in config.Profiles)
            Add(new ProfileViewModel(profile, AvailableDevices, audio));

        // Never show a blank editor: start the user with a snapshot profile if none exist.
        if (Profiles.Count == 0)
        {
            AddProfile();
        }
        else
        {
            RefreshHotkeyOptions();
        }

        // Refresh the "active" badges now, and whenever the app re-evaluates active state.
        _app.ActiveProfileChanged += OnActiveProfileChanged;
        RefreshActiveStates();

        // Open on the currently-active profile when there is one, else the first.
        SelectedProfile ??= Profiles.FirstOrDefault(p => p.IsActive) ?? Profiles.FirstOrDefault();
    }

    partial void OnIsDarkModeChanged(bool value)
    {
        Theming.ThemeManager.Apply(value);
        _config.IsDarkMode = value;
        _store.Save(_config);
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        try
        {
            if (value)
                StartupManager.Enable();
            else
                StartupManager.Disable();

            _config.StartWithWindows = value;
            _store.Save(_config);
            StatusMessage = value
                ? "This app will start with Windows (as administrator)."
                : "This app will no longer start with Windows.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Couldn't change the startup setting: {ex.Message}";
        }
    }

    private bool HasSelection => SelectedProfile is not null;

    [RelayCommand]
    private void AddProfile()
    {
        var model = new AudioProfile { HotkeyDigit = SmallestFreeDigit() };
        SnapshotCurrentInto(model);

        var vm = new ProfileViewModel(model, AvailableDevices, _audio);
        Add(vm);
        RefreshHotkeyOptions();
        SelectedProfile = vm;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void RemoveProfile()
    {
        if (SelectedProfile is null)
            return;
        SelectedProfile.PropertyChanged -= OnProfilePropertyChanged;
        Profiles.Remove(SelectedProfile);
        SelectedProfile = Profiles.FirstOrDefault();
        RefreshHotkeyOptions();
    }

    [RelayCommand]
    private void Save()
    {
        _config.Profiles.Clear();
        _config.Profiles.AddRange(Profiles.Select(vm => vm.ToModel()));
        _store.Save(_config);
        _app.OnProfilesChanged();
        RefreshActiveStates();
        StatusMessage = $"Saved {_config.Profiles.Count} profile(s).";
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ApplyNow()
    {
        if (SelectedProfile is null)
            return;
        _app.ApplyProfile(SelectedProfile.ToModel());
    }

    // --- Helpers ---

    private void Add(ProfileViewModel vm)
    {
        vm.PropertyChanged += OnProfilePropertyChanged;
        Profiles.Add(vm);
    }

    private void OnProfilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // When one profile takes/releases a digit, recompute everyone's available list.
        if (!_suppressHotkeyRefresh && e.PropertyName == nameof(ProfileViewModel.HotkeyDigit))
            RefreshHotkeyOptions();
    }

    /// <summary>Rebuilds every profile's hotkey list to exclude digits used by other profiles.</summary>
    private void RefreshHotkeyOptions()
    {
        _suppressHotkeyRefresh = true;
        try
        {
            foreach (ProfileViewModel profile in Profiles)
            {
                var usedByOthers = Profiles
                    .Where(p => p != profile && p.HotkeyDigit.HasValue)
                    .Select(p => p.HotkeyDigit!.Value)
                    .ToHashSet();

                int? keep = profile.HotkeyDigit; // preserve selection across the rebuild
                profile.AvailableHotkeys.Clear();
                profile.AvailableHotkeys.Add(null); // "None"
                foreach (int digit in DigitOrder)
                    if (!usedByOthers.Contains(digit))
                        profile.AvailableHotkeys.Add(digit);
                profile.HotkeyDigit = keep; // restore (always present, since others can't hold it)
            }
        }
        finally
        {
            _suppressHotkeyRefresh = false;
        }
    }

    /// <summary>Lowest numpad digit (1-9, then 0) not already used by a profile, or null if all taken.</summary>
    private int? SmallestFreeDigit()
    {
        var used = Profiles.Where(p => p.HotkeyDigit.HasValue).Select(p => p.HotkeyDigit!.Value).ToHashSet();
        foreach (int digit in DigitOrder)
            if (!used.Contains(digit))
                return digit;
        return null;
    }

    /// <summary>Fills a new profile with the current settings of the default output device.</summary>
    private void SnapshotCurrentInto(AudioProfile model)
    {
        try
        {
            string? defaultId = _audio.GetDefaultDeviceId();
            if (defaultId is null)
                return;

            AudioDeviceInfo? device = AvailableDevices.FirstOrDefault(d => d.Id == defaultId);
            if (device is not null)
            {
                model.Device = new DeviceSetting(device.Id, device.Name);
                model.Name = device.Name;
            }

            model.Volume = new VolumeSetting(_audio.GetVolume(defaultId));

            if (_audio.GetFormat(defaultId) is { } format)
                model.Format = format;
            if (_audio.GetEnhancements(defaultId) is { } enhancements)
                model.Enhancements = new EnhancementsSetting(enhancements);
            if (_audio.GetSpatial(defaultId) is { } spatialClsid && spatialClsid != Guid.Empty)
            {
                string providerName = _audio.GetSpatialProviders(defaultId)
                    .FirstOrDefault(p => p.Clsid == spatialClsid)?.Name ?? "Spatial";
                model.Spatial = new SpatialAudioSetting(spatialClsid, providerName);
            }
        }
        catch
        {
            // Snapshot is best-effort; a new profile with just a hotkey is fine.
        }
    }

    /// <summary>Recomputes which profiles are currently active and updates their list badges.</summary>
    public void RefreshActiveStates()
    {
        foreach (ProfileViewModel profile in Profiles)
            profile.IsActive = ActiveProfileMatcher.IsActive(profile.ToModel(), _audio);
    }

    private void OnActiveProfileChanged() => RefreshActiveStates();

    /// <summary>Detaches app-level event handlers; called when the settings window closes.</summary>
    public void Detach() => _app.ActiveProfileChanged -= OnActiveProfileChanged;
}
