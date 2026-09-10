using ApriConverter.App.Converters;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleModeEqualsConverterTests
{
    private readonly UpscaleModeEqualsConverter _converter = new();

    [Theory]
    [InlineData(UpscaleMode.Multiplier, "Multiplier", true)]
    [InlineData(UpscaleMode.Multiplier, "TargetResolution", false)]
    [InlineData(UpscaleMode.TargetResolution, "TargetResolution", true)]
    public void Convert_MatchesExpected(UpscaleMode mode, string parameter, bool expected)
    {
        _converter.Convert(mode, typeof(bool), parameter, null!).Should().Be(expected);
    }

    [Fact]
    public void ConvertBack_TrueWithValidParameter_ReturnsTheParsedEnum()
    {
        _converter.ConvertBack(true, typeof(UpscaleMode), "TargetResolution", null!).Should().Be(UpscaleMode.TargetResolution);
    }
}
