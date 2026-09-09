using ApriConverter.App.ViewModels;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class DownloadJobItemViewModelTests
{
    private static DownloadJob MakeJob(DownloadFormat format = DownloadFormat.Video, VideoQuality quality = VideoQuality.Best) => new()
    {
        Url = "https://www.youtube.com/watch?v=abc",
        Title = "Test Video",
        Format = format,
        Quality = quality,
        OutputFilePath = @"C:\out\test.mp4"
    };

    [Theory]
    [InlineData(0, "")]
    [InlineData(65, "1:05")]
    [InlineData(3661, "1:01:01")]
    public void DurationLabel_FormatsAsExpected(int totalSeconds, string expected)
    {
        var vm = new DownloadJobItemViewModel(MakeJob()) { Duration = TimeSpan.FromSeconds(totalSeconds) };

        vm.DurationLabel.Should().Be(expected);
    }

    [Fact]
    public void MetaLabel_VideoFormat_NonBestQuality_IncludesDurationAndResolution()
    {
        var vm = new DownloadJobItemViewModel(MakeJob(DownloadFormat.Video, VideoQuality.P1080)) { Duration = TimeSpan.FromSeconds(125) };

        vm.MetaLabel.Should().Be("2:05 · 1080p");
    }

    [Fact]
    public void MetaLabel_VideoFormat_BestQuality_OmitsResolution()
    {
        var vm = new DownloadJobItemViewModel(MakeJob(DownloadFormat.Video, VideoQuality.Best)) { Duration = TimeSpan.FromSeconds(60) };

        vm.MetaLabel.Should().Be("1:00");
    }

    [Fact]
    public void MetaLabel_AudioOnlyFormat_NeverIncludesResolution()
    {
        var vm = new DownloadJobItemViewModel(MakeJob(DownloadFormat.AudioOnly, VideoQuality.P1080)) { Duration = TimeSpan.FromSeconds(60) };

        vm.MetaLabel.Should().Be("1:00");
    }

    [Fact]
    public void MetaLabel_NoDurationKnown_VideoFormat_IsJustTheResolution()
    {
        var vm = new DownloadJobItemViewModel(MakeJob(DownloadFormat.Video, VideoQuality.P720));

        vm.MetaLabel.Should().Be("720p");
    }

    [Fact]
    public void MetaLabel_NoDurationAndBestQuality_IsEmpty()
    {
        var vm = new DownloadJobItemViewModel(MakeJob(DownloadFormat.Video, VideoQuality.Best));

        vm.MetaLabel.Should().BeEmpty();
    }
}
