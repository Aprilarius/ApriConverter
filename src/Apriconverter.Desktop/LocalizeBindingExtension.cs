using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Apriconverter.Core;

namespace Apriconverter.Desktop;

public sealed class LocalizeBindingExtension(string path) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => new MultiBinding {
        Mode = BindingMode.OneWay,
        Bindings = { new Binding(path), new Binding(nameof(UiText.Revision)) { Source = UiText.Current } },
        Converter = new LocalizedDisplayConverter()
    };
}

public sealed class LocalizedDisplayConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count > 0 ? Display(values[0]) : "";
    public static string Display(object? value) => value switch {
        null => "",
        _ when ReferenceEquals(value, AvaloniaProperty.UnsetValue) || value is BindingNotification => "",
        AppLanguage language => language.NativeName,
        SubtitleBurnSummary summary => summary.DisplayLabel,
        SubtitleTrackItem track => track.DisplayLabel,
        PruneTrackItem track => track.DisplayLabel,
        BatchTrackPreview track => track.DisplayLabel,
        AudioTrackChoice { Metadata: { } info } track => Audio(info, track.Index ?? info.Index),
        AudioSelectionItem { Metadata: { } info } track => Audio(info, track.Index),
        AudioTrackChoice track => UiText.T(track.Label),
        AudioSelectionItem track => UiText.T(track.Label),
        _ => UiText.T(OptionLabelConverter.RussianLabel(value?.ToString()) ?? "")
    };
    private static string Audio(AudioTrackInfo info, int index) => string.Join(" · ", new[] { $"№{index + 1}", info.Language, info.Title, info.Codec.ToUpperInvariant(),
        info.ChannelLayout.Length > 0 ? info.ChannelLayout : info.Channels > 0 ? UiText.T($"{info.Channels} кан.") : "" }.Where(text => !string.IsNullOrWhiteSpace(text)));
}
