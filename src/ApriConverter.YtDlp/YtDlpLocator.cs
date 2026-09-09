namespace ApriConverter.YtDlp;

public interface IYtDlpLocator
{
    string? Locate();
}

/// <summary>Finds the bundled yt-dlp.exe next to the app, mirroring FFmpegLocator's
/// "tools/&lt;name&gt;" convention — no settings-based override exists for this one yet since,
/// unlike ffmpeg, there's no plausible reason a user would already have a system yt-dlp install
/// this app should prefer over its own bundled, version-pinned copy.</summary>
public sealed class YtDlpLocator : IYtDlpLocator
{
    private readonly string _appDirectory;

    public YtDlpLocator(string appDirectory)
    {
        _appDirectory = appDirectory;
    }

    public string? Locate()
    {
        var path = Path.Combine(_appDirectory, "tools", "yt-dlp", "yt-dlp.exe");
        return File.Exists(path) ? path : null;
    }
}
