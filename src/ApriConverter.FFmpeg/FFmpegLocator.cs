using ApriConverter.Core.Abstractions;

namespace ApriConverter.FFmpeg;

public interface IFFmpegLocator
{
    FFmpegPaths? Locate();
}

public sealed class FFmpegLocator : IFFmpegLocator
{
    private readonly string _appDirectory;
    private readonly ISettingsStore _settingsStore;

    public FFmpegLocator(string appDirectory, ISettingsStore settingsStore)
    {
        _appDirectory = appDirectory;
        _settingsStore = settingsStore;
    }

    public FFmpegPaths? Locate()
    {
        var bundled = TryPaths(Path.Combine(_appDirectory, "tools", "ffmpeg"));
        if (bundled is not null) return bundled;

        var settings = _settingsStore.Load();
        if (!string.IsNullOrWhiteSpace(settings.FFmpegPath) && !string.IsNullOrWhiteSpace(settings.FFprobePath)
            && File.Exists(settings.FFmpegPath) && File.Exists(settings.FFprobePath))
        {
            return new FFmpegPaths(settings.FFmpegPath, settings.FFprobePath);
        }

        return null;
    }

    private static FFmpegPaths? TryPaths(string directory)
    {
        var ffmpeg = Path.Combine(directory, "ffmpeg.exe");
        var ffprobe = Path.Combine(directory, "ffprobe.exe");
        return File.Exists(ffmpeg) && File.Exists(ffprobe) ? new FFmpegPaths(ffmpeg, ffprobe) : null;
    }
}
