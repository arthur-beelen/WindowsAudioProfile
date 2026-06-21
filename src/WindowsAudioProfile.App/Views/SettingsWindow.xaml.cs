using System.Windows;

namespace WindowsAudioProfile.App.Views;

/// <summary>
/// Code-behind for the settings window. Intentionally empty of logic: everything is
/// driven by the bound <c>SettingsViewModel</c> (set as DataContext by the app).
/// </summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
    }
}
