using System.Linq;
using System.Windows;

namespace WindowsAudioProfile.App.Theming;

/// <summary>
/// Swaps the active color palette (Light/Dark) at runtime. Because controls reference
/// the brushes via DynamicResource, swapping the dictionary recolors the whole UI live.
/// </summary>
public static class ThemeManager
{
    // Absolute pack URIs into this assembly (assembly name is "WindowsAudioProfile").
    private const string LightUri = "pack://application:,,,/WindowsAudioProfile;component/Themes/Light.xaml";
    private const string DarkUri = "pack://application:,,,/WindowsAudioProfile;component/Themes/Dark.xaml";

    /// <summary>Applies the light or dark palette to the whole application.</summary>
    public static void Apply(bool dark)
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;

        // Remove whichever palette is currently loaded (identified by a key it defines).
        var current = dictionaries.FirstOrDefault(d => d.Contains("Brush.Window"));
        if (current is not null)
            dictionaries.Remove(current);

        dictionaries.Add(new ResourceDictionary { Source = new Uri(dark ? DarkUri : LightUri) });
    }
}
