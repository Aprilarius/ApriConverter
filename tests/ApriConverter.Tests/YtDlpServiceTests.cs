using ApriConverter.Core.Models;
using ApriConverter.YtDlp;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class NullYtDlpLocator : IYtDlpLocator
{
    public string? Locate() => null;
}

public class YtDlpServiceTests
{
    [Fact]
    public void ParseVideoInfoJson_SingleVideo_ReturnsTitleDurationAndThumbnail()
    {
        const string json = """
        {
            "title": "Big Buck Bunny",
            "duration": 596.5,
            "thumbnail": "https://example.com/thumb.jpg"
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.IsPlaylist.Should().BeFalse();
        info.Title.Should().Be("Big Buck Bunny");
        info.Duration.Should().Be(TimeSpan.FromSeconds(596.5));
        info.ThumbnailUrl.Should().Be("https://example.com/thumb.jpg");
        info.PlaylistEntries.Should().BeEmpty();
    }

    [Fact]
    public void ParseVideoInfoJson_SingleVideo_MissingDurationAndThumbnail_DefaultsGracefully()
    {
        const string json = """{ "title": "Live Stream" }""";

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.Duration.Should().Be(TimeSpan.Zero);
        info.ThumbnailUrl.Should().BeNull();
    }

    [Fact]
    public void ParseVideoInfoJson_Playlist_ExpandsEntriesById()
    {
        // Real --flat-playlist shape: entries carry "id" (preferred) — reconstructed into a full
        // watch URL, since "id" is the more reliable field across extractor versions.
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "id": "abc123", "title": "First video" },
                { "id": "def456", "title": "Second video" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.IsPlaylist.Should().BeTrue();
        info.PlaylistEntries.Should().HaveCount(2);
        info.PlaylistEntries[0].Url.Should().Be("https://www.youtube.com/watch?v=abc123");
        info.PlaylistEntries[0].Title.Should().Be("First video");
        info.PlaylistEntries[1].Url.Should().Be("https://www.youtube.com/watch?v=def456");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntryWithoutId_FallsBackToUrlField()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "url": "https://www.youtube.com/watch?v=xyz789", "title": "Only-url entry" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries.Should().ContainSingle();
        info.PlaylistEntries[0].Url.Should().Be("https://www.youtube.com/watch?v=xyz789");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntry_CarriesDurationAndThumbnailWhenPresent()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "id": "abc123", "title": "First video", "duration": 125.0, "thumbnail": "https://example.com/1.jpg" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries[0].Duration.Should().Be(TimeSpan.FromSeconds(125));
        info.PlaylistEntries[0].ThumbnailUrl.Should().Be("https://example.com/1.jpg");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntry_MissingDurationAndThumbnail_AreNull()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "id": "abc123", "title": "First video" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries[0].Duration.Should().BeNull();
        info.PlaylistEntries[0].ThumbnailUrl.Should().BeNull();
    }

    [Fact]
    public void ParseVideoInfoJson_NoSingularThumbnailField_FallsBackToLastOfThumbnailsArray()
    {
        // yt-dlp lists "thumbnails" smallest-to-largest — the last entry is the highest resolution.
        const string json = """
        {
            "title": "No Singular Thumbnail",
            "thumbnails": [
                { "url": "https://example.com/small.jpg" },
                { "url": "https://example.com/large.jpg" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.ThumbnailUrl.Should().Be("https://example.com/large.jpg");
    }

    [Fact]
    public void BuildArguments_EndsWithDashDashThenTheUrl_PreventingArgumentInjection()
    {
        // Security regression test: without a literal "--" immediately before the URL, yt-dlp's
        // own argument parser treats a URL starting with "-" as an option/flag instead of a
        // positional URL — confirmed empirically against the real yt-dlp binary this session
        // (a dash-prefixed string was silently swallowed as an unrecognized option without "--",
        // and correctly reported as "not a valid URL" with it). A user pasting attacker-supplied
        // text (e.g. from a malicious page's "copy link" button) into the URL field must never be
        // able to smuggle in a yt-dlp flag this way.
        var service = new YtDlpService(new NullYtDlpLocator(), "C:\\fake\\ffmpeg");
        var job = new DownloadJob
        {
            Url = "--exec=calc.exe",
            Title = "Suspicious",
            Format = DownloadFormat.Video,
            Quality = VideoQuality.Best,
            OutputFilePath = "C:\\out\\video.mp4"
        };

        var args = service.BuildArguments(job).ToList();

        args.Should().HaveCountGreaterThanOrEqualTo(2);
        args[^2].Should().Be("--", "the URL must be preceded by an end-of-options marker");
        args[^1].Should().Be(job.Url);
    }

    [Fact]
    public void BuildArguments_VideoFormat_AddsFaststartPostprocessorArgsForMerger()
    {
        // Found in code review: the same "-movflags +faststart" fix already applied to
        // Convert/Compress/Upscale was missing for Download. yt-dlp's Merger postprocessor
        // (which runs whenever bestvideo+bestaudio resolves to two separate streams — the common
        // case above the lowest quality tiers) shells to ffmpeg with "-c copy" and no faststart
        // flag, producing the identical unseekable/stuck-at-0:00 output.
        var service = new YtDlpService(new NullYtDlpLocator(), "C:\\fake\\ffmpeg");
        var job = new DownloadJob
        {
            Url = "https://example.com/watch?v=abc",
            Title = "Video",
            Format = DownloadFormat.Video,
            Quality = VideoQuality.Best,
            OutputFilePath = "C:\\out\\video.mp4"
        };

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("--postprocessor-args");
        args[args.IndexOf("--postprocessor-args") + 1].Should().Be("Merger+ffmpeg_o:-movflags +faststart");
    }

    [Fact]
    public void BuildArguments_AudioOnlyFormat_OmitsFaststartPostprocessorArgs()
    {
        // -movflags is mp4/mov-muxer-specific and Merger doesn't run for the audio-extraction
        // path at all (mp3 output) — the flag would be meaningless there.
        var service = new YtDlpService(new NullYtDlpLocator(), "C:\\fake\\ffmpeg");
        var job = new DownloadJob
        {
            Url = "https://example.com/watch?v=abc",
            Title = "Audio",
            Format = DownloadFormat.AudioOnly,
            Quality = VideoQuality.Best,
            OutputFilePath = "C:\\out\\audio.mp3"
        };

        var args = service.BuildArguments(job).ToList();

        args.Should().NotContain("--postprocessor-args");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntryWithNeitherIdNorUrl_IsSkipped()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "title": "Broken entry" },
                { "id": "good1", "title": "Good entry" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries.Should().ContainSingle();
        info.PlaylistEntries[0].Title.Should().Be("Good entry");
    }
}
