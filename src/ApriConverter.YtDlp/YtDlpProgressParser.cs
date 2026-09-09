using System.Globalization;
using System.Text.RegularExpressions;
using ApriConverter.Core.Models;

namespace ApriConverter.YtDlp;

/// <summary>Parses one yt-dlp "[download]" progress line. Real yt-dlp output (confirmed against
/// an actual run, not guessed):
///   [download]   0.5% of  218.53KiB at  918.59KiB/s ETA 00:00
///   [download] 100% of  218.53KiB in 00:00:00 at 4.79MiB/s   (final line: "in", not "at ... ETA")
/// A token scan (not one rigid sequence) so a future yt-dlp version reordering/adding fields —
/// exactly the class of problem found in FFmpegProgressParser — can't silently break this too.
///
/// Known simplification: when the selected format needs a separate video + audio download (the
/// common bestvideo+bestaudio case), yt-dlp reports each stream's own 0-100% independently, so
/// the overall bar visibly resets partway through a two-stream download instead of continuing
/// smoothly past 50%. Weighting the two streams into one continuous percentage would need
/// knowing each stream's size in advance and is left as a follow-up, not attempted here.</summary>
public sealed partial class YtDlpProgressParser
{
    [GeneratedRegex(@"\[download\]\s+(?<percent>[\d.]+)%\s+of\s+~?\s*(?<size>[\d.]+)(?<unit>[KMGT]i?B)")]
    private static partial Regex ProgressLineRegex();

    [GeneratedRegex(@"at\s+(?<speed>[\d.]+)(?<unit>[KMGT]i?B)/s")]
    private static partial Regex SpeedRegex();

    [GeneratedRegex(@"ETA\s+(?<eta>\d{1,2}:\d{2}(:\d{2})?)")]
    private static partial Regex EtaRegex();

    public DownloadProgress? TryParse(string line)
    {
        var match = ProgressLineRegex().Match(line);
        if (!match.Success) return null;

        var percent = double.Parse(match.Groups["percent"].Value, CultureInfo.InvariantCulture);
        var totalBytes = (long)ToBytes(double.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture), match.Groups["unit"].Value);
        var downloadedBytes = (long)(totalBytes * Math.Clamp(percent, 0, 100) / 100.0);

        var speedMatch = SpeedRegex().Match(line);
        var speedBytesPerSecond = speedMatch.Success
            ? ToBytes(double.Parse(speedMatch.Groups["speed"].Value, CultureInfo.InvariantCulture), speedMatch.Groups["unit"].Value)
            : 0.0;

        var etaMatch = EtaRegex().Match(line);
        TimeSpan? eta = etaMatch.Success && TryParseEta(etaMatch.Groups["eta"].Value, out var parsedEta) ? parsedEta : null;

        return new DownloadProgress(percent, downloadedBytes, totalBytes, speedBytesPerSecond, eta);
    }

    private static bool TryParseEta(string text, out TimeSpan result)
    {
        var parts = text.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[0], out var m1) && int.TryParse(parts[1], out var s1))
        {
            result = new TimeSpan(0, 0, m1, s1);
            return true;
        }
        if (parts.Length == 3 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m2) && int.TryParse(parts[2], out var s2))
        {
            result = new TimeSpan(0, h, m2, s2);
            return true;
        }
        result = TimeSpan.Zero;
        return false;
    }

    /// <summary>"KiB"/"MiB"/"GiB"/"TiB" (binary, yt-dlp's default) or "KB"/"MB"/... (decimal, seen
    /// on some builds/locales) — both are single letters followed by an optional "i", so the unit
    /// character alone (K/M/G/T) determines the multiplier regardless of which family it's from.</summary>
    private static double ToBytes(double value, string unit)
    {
        var isBinary = unit.Contains('i');
        double baseUnit = isBinary ? 1024.0 : 1000.0;
        var exponent = char.ToUpperInvariant(unit[0]) switch
        {
            'K' => 1,
            'M' => 2,
            'G' => 3,
            'T' => 4,
            _ => 0
        };
        return value * Math.Pow(baseUnit, exponent);
    }
}
