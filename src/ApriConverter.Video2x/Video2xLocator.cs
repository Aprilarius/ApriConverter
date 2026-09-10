namespace ApriConverter.Video2x;

public interface IVideo2xLocator
{
    string? Locate();
}

/// <summary>Finds the bundled video2x.exe next to the app — same "tools/&lt;name&gt;" bundled-
/// path convention as FFmpegLocator/YtDlpLocator.</summary>
public sealed class Video2xLocator : IVideo2xLocator
{
    private readonly string _appDirectory;

    public Video2xLocator(string appDirectory)
    {
        _appDirectory = appDirectory;
    }

    public string? Locate()
    {
        var path = Path.Combine(_appDirectory, "tools", "video2x", "video2x.exe");
        return File.Exists(path) ? path : null;
    }
}
