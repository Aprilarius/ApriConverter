using ApriConverter.App.Converters;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleMultiplierEqualsConverterTests
{
    private readonly UpscaleMultiplierEqualsConverter _converter = new();

    [Theory]
    [InlineData(UpscaleMultiplier.X2, "X2", true)]
    [InlineData(UpscaleMultiplier.X2, "X4", false)]
    [InlineData(UpscaleMultiplier.X4, "X4", true)]
    public void Convert_MatchesExpected(UpscaleMultiplier multiplier, string parameter, bool expected)
    {
        _converter.Convert(multiplier, typeof(bool), parameter, null!).Should().Be(expected);
    }
}
