using System.Globalization;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

/// <summary>Parses one ffmpeg stderr progress update ("frame=... time=... speed=...") into a
/// ConversionProgress. Rewritten as a token scan instead of one rigid sequential regex: real
/// ffmpeg builds don't all emit the same fields in the same order — a recent nightly appends an
/// "elapsed=" field the original regex never anticipated, and the field ORDER/PRESENCE is not
/// part of ffmpeg's stable CLI contract in the first place. A token scan reads whichever
/// "key=value" pairs are actually present, in whatever order, and ignores anything it doesn't
/// recognize — so a future ffmpeg build adding, removing, or reordering fields (anything short
/// of removing "time=" itself, the one field this class actually needs) can't silently stop
/// progress from ever updating again.</summary>
public sealed class FFmpegProgressParser
{
    public ConversionProgress? TryParse(string line, TimeSpan totalDuration)
    {
        // Progress lines are recognizable by having a "time=" token; ffmpeg's non-progress
        // stderr output (banner, per-stream metadata, codec configuration dumps, etc.) never
        // contains one. Cheap short-circuit before doing any token splitting.
        if (!line.Contains("time=", StringComparison.Ordinal)) return null;

        var fields = TokenizeKeyValuePairs(line);

        if (!fields.TryGetValue("time", out var timeText) || !TryParseFfmpegTime(timeText, out var currentTime))
            return null;

        var fps = fields.TryGetValue("fps", out var fpsText) && double.TryParse(fpsText, NumberStyles.Float, CultureInfo.InvariantCulture, out var fpsValue)
            ? fpsValue
            : 0.0;

        var speed = fields.TryGetValue("speed", out var speedText) && TryParseSpeed(speedText, out var speedValue)
            ? speedValue
            : 0.0;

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

    /// <summary>Splits an ffmpeg stats line into "key" -&gt; "value" pairs. Fields are
    /// whitespace-separated "key=value" tokens (ffmpeg pads short values with spaces after the
    /// "=", e.g. "fps=  0.0", so each token is matched at its OWN "=" rather than split on
    /// whitespace first — a naive whitespace split would otherwise treat "fps=" and "0.0" as two
    /// separate non-key-value tokens whenever ffmpeg inserts a space there).</summary>
    private static Dictionary<string, string> TokenizeKeyValuePairs(string line)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var position = 0;
        while (position < line.Length)
        {
            var equalsIndex = line.IndexOf('=', position);
            if (equalsIndex < 0) break;

            var keyStart = equalsIndex;
            while (keyStart > position && !char.IsWhiteSpace(line[keyStart - 1]))
                keyStart--;
            var key = line[keyStart..equalsIndex];

            var valueStart = equalsIndex + 1;
            while (valueStart < line.Length && line[valueStart] == ' ')
                valueStart++;
            var valueEnd = valueStart;
            while (valueEnd < line.Length && !char.IsWhiteSpace(line[valueEnd]))
                valueEnd++;

            if (key.Length > 0 && valueEnd > valueStart)
                result[key] = line[valueStart..valueEnd];

            position = valueEnd;
        }
        return result;
    }

    private static bool TryParseFfmpegTime(string value, out TimeSpan result) =>
        TimeSpan.TryParseExact(value, @"hh\:mm\:ss\.ff", CultureInfo.InvariantCulture, out result);

    /// <summary>"1.02x" -&gt; 1.02. ffmpeg's speed field always carries a trailing "x"; N/A
    /// appears in some early-frame updates before timing stabilizes.</summary>
    private static bool TryParseSpeed(string value, out double result)
    {
        var trimmed = value.EndsWith('x') ? value[..^1] : value;
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }
}
