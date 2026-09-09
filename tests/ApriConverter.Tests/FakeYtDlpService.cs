using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.Tests;

/// <summary>Minimal fake IYtDlpService for tests that only need a MainViewModel/DownloadQueueViewModel
/// to construct — never actually shells out to yt-dlp.</summary>
internal sealed class FakeYtDlpService : IYtDlpService
{
    public VideoInfo InfoToReturn { get; set; } = new("Fake Video", TimeSpan.FromSeconds(60), null, false, Array.Empty<PlaylistEntry>());

    public Task<VideoInfo> FetchInfoAsync(string url, CancellationToken cancellationToken = default) =>
        Task.FromResult(InfoToReturn);

    public Task DownloadAsync(DownloadJob job, IProgress<DownloadProgress> progress, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
