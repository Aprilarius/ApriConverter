using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace ApriConverter.App.Converters;

/// <summary>Used by the queue row's edit-icon button — highlights the pencil glyph in the
/// accent color once HasEdit is true, so the user can see at a glance which files have edits
/// applied without opening each one.</summary>
public sealed class BoolToAccentOrNeutralBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var hasEdit = value is true;
        var resourceKey = hasEdit ? "AccentBrush" : "Neutral600Brush";
        return System.Windows.Application.Current.TryFindResource(resourceKey) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
