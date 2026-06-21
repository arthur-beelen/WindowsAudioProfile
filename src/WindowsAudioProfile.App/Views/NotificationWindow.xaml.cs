using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WindowsAudioProfile.Core.Profiles;

namespace WindowsAudioProfile.App.Views;

/// <summary>
/// A small themed toast shown bottom-right when a profile is applied: profile-number
/// badge, name, and one status line per setting. Fades in, auto-dismisses, click to close.
/// </summary>
public partial class NotificationWindow : Window
{
    private readonly DispatcherTimer _closeTimer;

    public NotificationWindow(string profileName, int? number, IReadOnlyList<SettingResult> results)
    {
        InitializeComponent();

        TitleText.Text = profileName;
        if (number is int digit)
            NumberText.Text = digit.ToString();
        else
            NumberBadge.Visibility = Visibility.Collapsed;

        if (results.Count == 0)
        {
            EmptyText.Visibility = Visibility.Visible;
        }
        else
        {
            LinesControl.ItemsSource = results
                .Select(r => new NotificationLine { Label = r.Setting, Detail = r.Detail, Success = r.Success })
                .ToList();
        }

        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _closeTimer.Tick += (_, _) => BeginClose();

        Loaded += OnLoaded;
        MouseLeftButtonDown += (_, _) => BeginClose();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Anchor to the bottom-right of the working area (just above the taskbar).
        Rect workArea = SystemParameters.WorkArea;
        Left = workArea.Right - ActualWidth;
        Top = workArea.Bottom - ActualHeight;

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        _closeTimer.Start();
    }

    private void BeginClose()
    {
        _closeTimer.Stop();
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }
}
