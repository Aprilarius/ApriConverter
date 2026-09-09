using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

/// <summary>Shells out to yt-dlp for metadata lookup and the actual download — mirrors
/// IMediaProbe/IConversionEngine's split (a cheap lookup call, a separate long-running one with
/// progress) rather than one do-everything method.</summary>
public interface IYtDlpService
{
    /// <summary>Fetches title/duration/thumbnail — and, for a playlist URL, every entry's own
    /// URL/title — without downloading any media.</summary>
    Task<VideoInfo> FetchInfoAsync(string url, CancellationToken cancellationToken = default);

    Task DownloadAsync(DownloadJob job, IProgress<DownloadProgress> progress, CancellationToken cancellationToken = default);
}
