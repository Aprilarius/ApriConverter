using System.Linq;
using System.Windows;
using Microsoft.Win32;
using ApriConverter.App.Abstractions;

namespace ApriConverter.App.Services;

public sealed class ThemeService : IThemeService
{
    private static readonly string[] ThemeFileNames = { "Light.xaml", "Dark.xaml" };

    public void ApplyTheme(string themeName)
    {
        var resolved = themeName == "System" ? ResolveSystemTheme() : themeName;

        var dictUri = resolved switch
        {
            "Dark" => new Uri("Themes/Dark.xaml", UriKind.Relative),
            _ => new Uri("Themes/Light.xaml", UriKind.Relative)
        };

        var newDict = new ResourceDictionary { Source = dictUri };
        var app = Application.Current;
        var existing = app.Resources.MergedDictionaries
            .FirstOrDefault(d => d.Source is not null && ThemeFileNames.Any(name => d.Source.OriginalString.EndsWith(name, StringComparison.Ordinal)));
        if (existing is not null)
            app.Resources.MergedDictionaries.Remove(existing);
        app.Resources.MergedDictionaries.Add(newDict);
    }

    /// <summary>
    /// Reads the current Windows 10/11 app theme (light/dark) from the registry.
    /// Falls back to Light if the key is missing or unreadable (older Windows, locked-down policy).
    /// </summary>
    private static string ResolveSystemTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            if (value is int intValue)
                return intValue == 0 ? "Dark" : "Light";
        }
        catch (Exception)
        {
            // Registry access can fail under restrictive policy — fall back below.
        }

        return "Light";
    }
}
