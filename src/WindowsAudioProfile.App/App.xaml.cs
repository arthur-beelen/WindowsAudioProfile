using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using H.NotifyIcon;
using WindowsAudioProfile.App.Hotkeys;
using WindowsAudioProfile.App.Startup;
using WindowsAudioProfile.App.ViewModels;
using WindowsAudioProfile.App.Views;
using WindowsAudioProfile.Core.Audio;
using WindowsAudioProfile.Core.Config;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.App;

/// <summary>
/// Application entry point and "composition root": creates the audio engine, tray icon,
/// and hotkey manager, and wires them together. The app runs headless in the tray; the
/// settings window is opened on demand.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "WindowsAudioProfile.SingleInstance";

    private Mutex? _instanceMutex;
    private TaskbarIcon? _trayIcon;
    private HotkeyManager? _hotkeys;
    private SettingsWindow? _settingsWindow;
    private NotificationWindow? _notification;
    private AudioChangeMonitor? _audioChanges;
    private DispatcherTimer? _changeTimer;   // waits for a burst of change notifications to end
    private DispatcherTimer? _fallbackTimer; // in case a change comes without a notification
    private DispatcherTimer? _memoryTimer;   // see ReleaseMemorySoon
    private (string? Name, int? Digit)? _shownInTray; // what the tray icon currently displays
    private Icon? _generatedTrayIcon; // current dynamically-rendered tray icon (disposed on replace)

    /// <summary>Raised on the UI thread whenever the active-profile evaluation may have changed.</summary>
    public event Action? ActiveProfileChanged;

    private readonly ConfigStore _configStore = new();
    private readonly IAudioController _audio = new CoreAudioController();
    private AppConfig _config = new();
    private ProfileApplier _applier = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Only one copy of the app may run at a time.
        if (!TryBecomeOnlyInstance())
        {
            MessageBox.Show("Windows Audio Profile is already running (check the system tray).",
                "Already running", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Draw with the CPU. Otherwise WPF loads the graphics driver into the process for the first
        // window, which costs about 100 MB and is never released. These windows are tiny.
        System.Windows.Media.RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // The app stays alive in the tray even when no window is open.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _config = _configStore.Load();
        _applier = new ProfileApplier(_audio);

        // Apply the saved color theme before any window is shown.
        Theming.ThemeManager.Apply(_config.IsDarkMode);

        _hotkeys = new HotkeyManager();
        _hotkeys.HotkeyPressed += OnHotkeyPressed;
        RegisterHotkeys();

        CreateTrayIcon();

        TrackActiveProfile();

        // Off the UI thread because it starts schtasks.exe. A failure is retried next time.
        Task.Run(() =>
        {
            try { StartupManager.MigrateOldTask(); }
            catch { /* the old task keeps working meanwhile */ }
        });
    }

    /// <summary>Claims the single-instance mutex; false if another copy already has it.</summary>
    private bool TryBecomeOnlyInstance()
    {
        try
        {
            _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isNew);
            return isNew;
        }
        catch (UnauthorizedAccessException)
        {
            return false; // held by a copy running as administrator (version 1.0 always did)
        }
    }

    /// <summary>
    /// Keeps the tray icon and the settings window in step with the system, also when something
    /// is changed outside the app (e.g. in the Windows sound menu).
    /// </summary>
    private void TrackActiveProfile()
    {
        // One change causes a burst of notifications, so refresh once it has been quiet briefly.
        _changeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _changeTimer.Tick += (_, _) =>
        {
            _changeTimer.Stop();
            _audioChanges?.FollowDefaultDeviceVolume();
            RefreshActiveProfile();
        };

        _audioChanges = new AudioChangeMonitor();
        // Notifications arrive on a Windows audio thread; hop to the UI thread without blocking it.
        _audioChanges.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            _changeTimer.Stop();
            _changeTimer.Start();
        });

        _fallbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _fallbackTimer.Tick += (_, _) => RefreshActiveProfile();
        _fallbackTimer.Start();
        RefreshActiveProfile();
    }

    /// <summary>Re-reads the current config and registers a hotkey for every profile that has one.</summary>
    private void RegisterHotkeys()
    {
        _hotkeys!.UnregisterAll();
        foreach (AudioProfile profile in _config.Profiles)
        {
            if (profile.HotkeyDigit is int digit)
                _hotkeys.Register(digit);
        }
    }

    private void OnHotkeyPressed(int digit)
    {
        AudioProfile? profile = _config.Profiles.FirstOrDefault(p => p.HotkeyDigit == digit);
        if (profile is not null)
            ApplyProfile(profile);
    }

    /// <summary>
    /// Applies a profile and shows a custom notification summarising what happened. Runs on a
    /// background thread because re-initializing audio can block for a few seconds.
    /// </summary>
    public void ApplyProfile(AudioProfile profile)
    {
        Task.Run(() =>
        {
            ProfileApplyResult result = _applier.Apply(profile);
            Dispatcher.Invoke(() =>
            {
                ShowNotification(result, profile.HotkeyDigit);
                RefreshActiveProfile();
            });
        });
    }

    private void ShowNotification(ProfileApplyResult result, int? number)
    {
        _notification?.Close();
        var notification = new NotificationWindow(result.ProfileName, number, result.Results);
        notification.Closed += (_, _) =>
        {
            if (ReferenceEquals(_notification, notification))
                _notification = null;
            ReleaseMemorySoon();
        };
        _notification = notification;
        notification.Show();
    }

    private void CreateTrayIcon()
    {
        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "Windows Audio Profile",
            Icon = SystemIcons.Application, // placeholder; replaced with a custom .ico later
        };

        var menu = new ContextMenu();

        var settingsItem = new MenuItem { Header = "Settings…" };
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);

        menu.Items.Add(new Separator());

        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => ExitApp();
        menu.Items.Add(exitItem);

        _trayIcon.ContextMenu = menu;
        _trayIcon.TrayMouseDoubleClick += (_, _) => OpenSettings();

        // When the TaskbarIcon is built in code (not declared in XAML), the native tray
        // icon is NOT created automatically — we must force it. Without this the process
        // runs but no icon ever appears.
        _trayIcon.ForceCreate();

        // Immediate confirmation that the app started and the icon is live.
        _trayIcon.ShowNotification("Windows Audio Profile", "Running in the tray. Double-click the icon to open settings.");
    }

    /// <summary>Opens (or focuses) the settings window. Closing it does not exit the app.</summary>
    public void OpenSettings()
    {
        if (_settingsWindow is null)
        {
            var viewModel = new SettingsViewModel(_configStore, _config, _audio, this);
            _settingsWindow = new SettingsWindow { DataContext = viewModel };
            _settingsWindow.Closed += (_, _) =>
            {
                viewModel.Detach();
                _settingsWindow = null;
                ReleaseMemorySoon();
            };
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.Activate();
        }
    }

    /// <summary>
    /// Returns a closed window's memory to Windows. The app then sits idle in the tray, so .NET
    /// would have no reason to clean up by itself. Waits a moment because WPF still holds on to a
    /// window while it is closing, and starts over if another one closes meanwhile.
    /// </summary>
    private void ReleaseMemorySoon()
    {
        if (_memoryTimer is null)
        {
            _memoryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _memoryTimer.Tick += (_, _) =>
            {
                _memoryTimer.Stop();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            };
        }
        _memoryTimer.Stop();
        _memoryTimer.Start();
    }

    /// <summary>Called by the settings window after profiles change, to refresh hotkeys.</summary>
    public void OnProfilesChanged() => RegisterHotkeys();

    /// <summary>
    /// Re-evaluates which profile is currently active and reflects it in the tray icon + tooltip,
    /// then notifies any open settings window (via <see cref="ActiveProfileChanged"/>). UI thread.
    /// </summary>
    public void RefreshActiveProfile()
    {
        AudioProfile? active = ActiveProfileMatcher.FindActive(_config.Profiles, _audio);
        UpdateTray(active);
        ActiveProfileChanged?.Invoke();
    }

    private void UpdateTray(AudioProfile? active)
    {
        if (_trayIcon is null || _shownInTray == (active?.Name, active?.HotkeyDigit))
            return;
        _shownInTray = (active?.Name, active?.HotkeyDigit);

        if (active is null)
        {
            _trayIcon.ToolTipText = "Windows Audio Profile";
            SetTrayIcon(SystemIcons.Application, generated: false);
            return;
        }

        _trayIcon.ToolTipText = $"Windows Audio Profile — Active: {active.Name}";
        if (active.HotkeyDigit is int digit)
            SetTrayIcon(RenderDigitIcon(digit), generated: true);
        else
            SetTrayIcon(SystemIcons.Application, generated: false);
    }

    /// <summary>Swaps the tray icon, disposing the previously generated one to avoid GDI leaks.</summary>
    private void SetTrayIcon(Icon icon, bool generated)
    {
        _trayIcon!.Icon = icon;
        if (_generatedTrayIcon is not null && !ReferenceEquals(_generatedTrayIcon, icon))
            _generatedTrayIcon.Dispose();
        _generatedTrayIcon = generated ? icon : null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>Renders a small round accent badge with the profile's numpad digit as a tray icon.</summary>
    private static Icon RenderDigitIcon(int digit)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using var background = new SolidBrush(Color.FromArgb(0x2D, 0x7D, 0xD2));
            g.FillEllipse(background, 1, 1, 30, 30);
            using var font = new System.Drawing.Font("Segoe UI", 17, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var foreground = new SolidBrush(Color.White);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            g.DrawString(digit.ToString(), font, foreground, new RectangleF(0, 0, 32, 32), format);
        }

        // GetHicon hands back an unmanaged HICON we must destroy after cloning into a managed Icon.
        IntPtr handle = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private void ExitApp()
    {
        _fallbackTimer?.Stop();
        _changeTimer?.Stop();
        _memoryTimer?.Stop();
        _audioChanges?.Dispose();
        _trayIcon?.Dispose();
        _generatedTrayIcon?.Dispose();
        _hotkeys?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        Shutdown();
    }
}
