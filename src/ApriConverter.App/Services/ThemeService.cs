using System.Linq;
using System.Windows;
using ApriConverter.App.Abstractions;

namespace ApriConverter.App.Services;

public sealed class ThemeService : IThemeService
{
    public void ApplyTheme(string themeName)
    {
        var dictUri = themeName switch
        {
            "Light" => new Uri("Themes/Light.xaml", UriKind.Relative),
            "Black" => new Uri("Themes/Black.xaml", UriKind.Relative),
            _ => new Uri("Themes/Dark.xaml", UriKind.Relative)
        };

        var newDict = new ResourceDictionary { Source = dictUri };
        var app = Application.Current;
        var existing = app.Resources.MergedDictionaries
            .FirstOrDefault(d => d.Source is not null && d.Source.OriginalString.Contains("Themes/"));
        if (existing is not null)
            app.Resources.MergedDictionaries.Remove(existing);
        app.Resources.MergedDictionaries.Add(newDict);
    }
}
