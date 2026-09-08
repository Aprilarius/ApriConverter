using System.Globalization;
using System.Text.RegularExpressions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed partial class FFmpegProgressParser
{
    [GeneratedRegex(@"frame=\s*(?<frame>\d+)\s+fps=\s*(?<fps>[\d.]+)\s+q=\S+\s+(?:size|Lsize)=\s*\S+\s+time=(?<time>\d{2}:\d{2}:\d{2}\.\d{2})\s+bitrate=\s*\S+\s+speed=\s*(?<speed>[\d.]+)x")]
    private static partial Regex ProgressLineRegex();

    public ConversionProgress? TryParse(string line, TimeSpan totalDuration)
    {
        var match = ProgressLineRegex().Match(line);
        if (!match.Success) return null;

        var currentTime = ParseFfmpegTime(match.Groups["time"].Value);
        var fps = double.Parse(match.Groups["fps"].Value, CultureInfo.InvariantCulture);
        var speed = double.Parse(match.Groups["speed"].Value, CultureInfo.InvariantCulture);

        var percent = totalDuration > TimeSpan.Zero
            ? Math.Clamp(currentTime.TotalSeconds / totalDuration.TotalSeconds * 100.0, 0, 100)
            : 0;

        TimeSpan? eta = null;
        if (speed > 0 && totalDuration > TimeSpan.Zero)
        {
            var remaining = totalDuration - currentTime;
            if (remaining > TimeSpan.Zero)
                eta = TimeSpan.FromSeconds(remaining.TotalSeconds / speed);
        }

        return new ConversionProgress(percent, currentTime, fps, speed, eta);
    }

    private static TimeSpan ParseFfmpegTime(string value) =>
        TimeSpan.ParseExact(value, @"hh\:mm\:ss\.ff", CultureInfo.InvariantCulture);
}
