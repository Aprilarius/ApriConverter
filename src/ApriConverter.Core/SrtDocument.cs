using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Apriconverter.Core;

public sealed record SubtitleCue(double Start, double End, string Text);

/// <summary>Bounded text input. No encoding guesses and no execution of subtitle contents.</summary>
public sealed record SrtDocument(string Content, IReadOnlyList<SubtitleCue> Cues)
{
    public const int MaximumBytes = 8 * 1024 * 1024;
    public static SrtDocument Read(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".srt", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Выберите локальный файл SRT с полным путём.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > MaximumBytes) throw new ArgumentException("SRT должен быть непустым и не больше 8 МиБ.");
        var bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes);
        string text;
        try {
            text = bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }) ? new UnicodeEncoding(false, true, true).GetString(bytes, 2, bytes.Length - 2)
                : bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }) ? new UnicodeEncoding(true, true, true).GetString(bytes, 2, bytes.Length - 2)
                : new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        } catch (DecoderFallbackException error) { throw new ArgumentException("Не удалось прочитать SRT. Сохраните файл в UTF-8.", error); }
        return Parse(text);
    }
    public static SrtDocument Parse(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaximumBytes || text.Contains('\0')) throw new ArgumentException("Некорректный или слишком большой SRT.");
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        var blocks = Regex.Split(text, @"\n(?:[ \t]*\n)+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
        if (blocks.Length is 0 or > 50000) throw new ArgumentException("Слишком много или нет фрагментов SRT.");
        var cues = new List<SubtitleCue>(); var result = new StringBuilder();
        foreach (var block in blocks) {
            var lines = block.Split('\n');
            if (lines.Length < 3 || !int.TryParse(lines[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 0 || block.Length > 32768) throw new ArgumentException("Проверьте структуру SRT: номер, время и текст каждого фрагмента.");
            var time = Regex.Match(lines[1], @"^(\d{2,3}):([0-5]\d):([0-5]\d)[,.](\d{3})\s+-->\s+(\d{2,3}):([0-5]\d):([0-5]\d)[,.](\d{3})\s*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
            if (!time.Success) throw new ArgumentException("Проверьте временные метки SRT.");
            double Seconds(int start) => int.Parse(time.Groups[start].Value, CultureInfo.InvariantCulture) * 3600d + int.Parse(time.Groups[start + 1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(time.Groups[start + 2].Value, CultureInfo.InvariantCulture) + int.Parse(time.Groups[start + 3].Value, CultureInfo.InvariantCulture) / 1000d;
            var from = Seconds(1); var to = Seconds(5); var caption = string.Join('\n', lines.Skip(2)).Trim();
            if (to <= from || caption.Length == 0 || cues.Count > 0 && from < cues[^1].Start) throw new ArgumentException("Время SRT должно возрастать, а конец быть позже начала.");
            cues.Add(new(from, to, caption));
            result.Append(cues.Count.ToString(CultureInfo.InvariantCulture)).Append('\n').Append(lines[1].Replace('.', ',').Trim()).Append('\n').Append(caption).Append("\n\n");
        }
        return new(result.ToString(), cues.AsReadOnly());
    }
}
