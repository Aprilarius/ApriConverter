using System.Globalization;
using System.Text;
using ApriConverter.Core.Models;

namespace ApriConverter.Video2x;

/// <summary>Parses one video2x stdout progress line into an UpscaleProgress. Real captured
/// format (verified against the actual v6.4.0 binary, not guessed — see the design spec for the
/// full capture):
///   frame=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00
/// Every update is preceded by a literal ANSI "clear line" escape sequence ("\x1b[K") right
/// after a carriage return — StreamReader.ReadLineAsync splits on a bare '\r' too (confirmed
/// empirically earlier this project), so each update DOES arrive as its own line, but with that
/// escape sequence still attached at the start. Percent is already computed by video2x itself
/// (unlike ffmpeg's own progress lines, which only give a raw timestamp) — no need to divide
/// frame counts ourselves except as a fallback when the "(NN.NN%)" text is missing/malformed.</summary>
public sealed class Video2xProgressParser
{
    public UpscaleProgress? TryParse(string line)
    {
        var cleaned = StripAnsiCsiSequences(line);

        var frameIndex = cleaned.IndexOf("frame=", StringComparison.Ordinal);
        if (frameIndex < 0) return null;
        cleaned = cleaned[frameIndex..];

        var fields = cleaned.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 0) return null;

        var frameField = fields[0]; // "frame=4/20 (20.00%)"
        var equalsIndex = frameField.IndexOf('=');
        if (equalsIndex < 0) return null;
        var frameValue = frameField[(equalsIndex + 1)..].Trim();

        var parenIndex = frameValue.IndexOf('(');
        var fractionText = (parenIndex >= 0 ? frameValue[..parenIndex] : frameValue).Trim();
        var slashParts = fractionText.Split('/');
        if (slashParts.Length != 2
            || !int.TryParse(slashParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var currentFrame)
            || !int.TryParse(slashParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var totalFrames))
            return null;

        var percent = totalFrames > 0 ? Math.Clamp(currentFrame * 100.0 / totalFrames, 0, 100) : 0.0;
        if (parenIndex >= 0)
        {
            var percentText = frameValue[(parenIndex + 1)..].TrimEnd(')', '%', ' ');
            if (double.TryParse(percentText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedPercent))
                percent = parsedPercent;
        }

        var fps = 0.0;
        TimeSpan? eta = null;
        for (var i = 1; i < fields.Length; i++)
        {
            var field = fields[i];
            var eq = field.IndexOf('=');
            if (eq < 0) continue;
            var key = field[..eq].Trim();
            var value = field[(eq + 1)..].Trim();

            if (key == "fps" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedFps))
                fps = parsedFps;
            else if (key == "remaining" && TimeSpan.TryParseExact(value, @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var parsedEta))
                eta = parsedEta;
        }

        return new UpscaleProgress(percent, currentFrame, totalFrames, fps, eta);
    }

    /// <summary>Strips ANSI CSI escape sequences (ESC '[' ... final-letter), e.g. the "\x1b[K"
    /// "clear line" sequence video2x prefixes every progress update with.</summary>
    private static string StripAnsiCsiSequences(string input)
    {
        var sb = new StringBuilder(input.Length);
        var i = 0;
        while (i < input.Length)
        {
            if (input[i] == '\x1b' && i + 1 < input.Length && input[i + 1] == '[')
            {
                var j = i + 2;
                while (j < input.Length && !char.IsLetter(input[j])) j++;
                i = j < input.Length ? j + 1 : j;
                continue;
            }
            sb.Append(input[i]);
            i++;
        }
        return sb.ToString();
    }
}
