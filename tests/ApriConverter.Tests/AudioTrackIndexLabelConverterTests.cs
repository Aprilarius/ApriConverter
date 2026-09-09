using System.Globalization;
using ApriConverter.App.Converters;
using ApriConverter.App.Resources;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

/// <summary>Guards against this reverting to its previous hardcoded-Russian literals — the Edit
/// screen's audio-track ComboBox is real, visible UI, not a dev-facing string.</summary>
public class AudioTrackIndexLabelConverterTests
{
    private readonly AudioTrackIndexLabelConverter _converter = new();

    [Fact]
    public void Convert_NullIndex_ReturnsLocalizedDefaultLabel()
    {
        _converter.Convert(null, typeof(string), null, CultureInfo.InvariantCulture).Should().Be(Strings.Edit_AudioTrackDefault);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    public void Convert_TrackIndex_ReturnsOneBasedLocalizedLabel(int index, int expectedDisplayNumber)
    {
        var result = _converter.Convert(index, typeof(string), null, CultureInfo.InvariantCulture);

        result.Should().Be(string.Format(Strings.Edit_AudioTrackFormat, expectedDisplayNumber));
    }
}
