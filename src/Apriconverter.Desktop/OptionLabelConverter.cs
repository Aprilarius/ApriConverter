using System.Globalization;
using Avalonia.Data.Converters;
namespace Apriconverter.Desktop;
public sealed class OptionLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => UiText.T(RussianLabel(value?.ToString()) ?? "");
    public static string? RussianLabel(string? value) => value switch {
        "Same as source" => "Как в исходнике", "Balanced" => "Баланс", "Best quality" => "Лучшее качество",
        "Maximum speed" => "Быстро", "Turbo" => "Максимальная скорость", "Best" => "Лучшее доступное",
        "Audio · MP3" => "Аудио · MP3", "60 fps" => "60 кадров/с", "30 fps" => "30 кадров/с", "24 fps" => "24 кадра/с", var text => text
    };
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
