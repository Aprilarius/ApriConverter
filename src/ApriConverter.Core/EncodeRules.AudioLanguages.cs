using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Apriconverter.Core;

public static partial class EncodeRules
{
    public static string CanonicalAudioLanguages(string value)
    {
        if (value.Length is 0 or > 512) throw new ArgumentException("Проверьте языковые коды.");
        var codes = value.Split(',', StringSplitOptions.TrimEntries).Select(AudioLanguageResolver.Normalize).ToArray();
        if (codes.Length > 26 || codes.Any(x => x == null) || codes.Distinct().Count() != codes.Length) throw new ArgumentException("Проверьте языковые коды.");
        return string.Join(',', codes.Order(StringComparer.Ordinal));
    }
    private static bool ValidAudioLanguageShape(EncodeOptions options)
    {
        if (options.AudioLanguages == null) return options.AudioPrimaryLanguage == null && options.AudioSourceIdentity == null;
        try {
            var codes = CanonicalAudioLanguages(options.AudioLanguages).Split(',');
            return !options.MuteAudio && options.AudioTrack == null
                && (options.AudioPrimaryLanguage == null || AudioLanguageResolver.Normalize(options.AudioPrimaryLanguage) is { } primary && codes.Contains(primary))
                && (options.AudioSourceIdentity == null ? options.AudioSelection == null && options.PrimaryAudioTrack == null
                    : options.AudioSourceIdentity.Length == 64 && options.AudioSourceIdentity.All(char.IsAsciiHexDigit) && options.AudioSelection != null && options.PrimaryAudioTrack != null);
        } catch (ArgumentException) { return false; }
    }
    public static string AudioIdentity(MediaInfo media) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
        media.Bytes, media.SourceStamp, media.AudioTracks, Tracks = media.AudioStreams.Select(x => new { x.Index, x.Language, x.Title, x.Codec, x.Channels, x.ChannelLayout, x.IsDefault })
    }))));
    public static EncodeOptions ResolveAudioOptions(MediaInfo media, EncodeOptions options)
    {
        if (options.StreamCopy || options.AudioLanguages == null) return options;
        if (!ValidAudioLanguageShape(options) || media.AudioStreams.Count != media.AudioTracks) throw new ArgumentException("Проверьте языковое правило и актуальные дорожки исходника.");
        var identity = AudioIdentity(media);
        if (options.AudioSourceIdentity != null && options.AudioSourceIdentity != identity) throw new ArgumentException("Исходник изменился после проверки языков. Обновите файл в очереди и повторите проверку.");
        var languages = CanonicalAudioLanguages(options.AudioLanguages);
        var preferred = options.AudioPrimaryLanguage == null ? null : AudioLanguageResolver.Normalize(options.AudioPrimaryLanguage);
        var tracks = media.AudioStreams.Select(x => new PruneAudioTrack(x.Index, "", x.IsDefault, null, x.Channels) { Language = x.Language, Title = x.Title, Codec = x.Codec }).ToArray();
        var resolved = AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Languages, languages.Split(','), preferred));
        if (!resolved.IsValid) throw new ArgumentException(resolved.Issue switch {
            AudioRuleIssue.UnknownLanguage => "Есть дорожки без известного языка. Выберите звук вручную или явно оставьте весь звук.",
            AudioRuleIssue.MissingLanguage => "Запрошенный язык отсутствует. Выберите звук вручную, оставьте весь звук или исключите файл.",
            AudioRuleIssue.AmbiguousPrimary => "Основная дорожка неоднозначна. Выберите её вручную.",
            _ => "Проверьте языковое правило и актуальные дорожки исходника."
        });
        return options with { AudioLanguages = languages, AudioPrimaryLanguage = preferred, AudioSelection = string.Join(',', resolved.Selected),
            PrimaryAudioTrack = resolved.Primary, AudioSourceIdentity = identity };
    }
    public static bool SameResultOptions(EncodeOptions? actual, EncodeOptions? target, MediaInfo media)
    {
        if (actual == null || target == null) return false;
        try {
            if (actual.AudioSourceIdentity != null && media.SourceStamp != 0) {
                var file = new FileInfo(media.Path); if (!file.Exists || file.Length != media.Bytes || file.LastWriteTimeUtc.Ticks != media.SourceStamp) return false;
            }
            return SameResultOptions(ResolveAudioOptions(media, actual), ResolveAudioOptions(media, target), media.IsHdr);
        } catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }
}
