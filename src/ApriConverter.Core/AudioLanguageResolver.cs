namespace Apriconverter.Core;

public enum AudioRuleMode { All, Languages, Explicit, Silent }
public enum AudioRuleIssue { None, InvalidRule, UnknownLanguage, MissingLanguage, EmptySelection, MissingTrack, AmbiguousPrimary }
public sealed record AudioLanguageRule(AudioRuleMode Mode, IReadOnlyList<string>? Languages = null,
    string? PrimaryLanguage = null, IReadOnlyList<int>? Indices = null, int? PrimaryIndex = null);
public sealed record ResolvedAudioRule(IReadOnlyList<int> Selected, int? Primary, AudioRuleIssue Issue)
{
    public bool IsValid => Issue == AudioRuleIssue.None;
}

/// <summary>Pure selection. Tags are normalized explicitly; names/titles are never used to guess a language.</summary>
public static class AudioLanguageResolver
{
    private static readonly Dictionary<string, string> Aliases = BuildAliases();
    private static Dictionary<string, string> BuildAliases()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in new[] { "ru rus", "en eng", "az aze", "it ita", "de deu ger", "fr fra fre", "es spa", "pt por", "tr tur", "uk ukr", "ja jpn", "ko kor", "zh zho chi", "ar ara", "hi hin", "pl pol", "nl nld dut", "cs ces cze", "sv swe", "fi fin", "da dan", "no nor", "fa fas per", "he heb", "ka kat geo", "hy hye arm" }) {
            var tokens = group.Split(' '); foreach (var token in tokens) result[token] = tokens[0];
        }
        return result;
    }
    public static string? Normalize(string? language) => language != null && Aliases.TryGetValue(language.Trim().ToLowerInvariant(), out var code) ? code : null;
    public static ResolvedAudioRule Resolve(IReadOnlyList<PruneAudioTrack> tracks, AudioLanguageRule rule)
    {
        ResolvedAudioRule Fail(AudioRuleIssue issue) => new(Array.Empty<int>(), null, issue);
        if (!Enum.IsDefined(rule.Mode) || tracks.Count > 128 || tracks.Select(x => x.Index).Distinct().Count() != tracks.Count || tracks.Where((track, index) => track.Index != index).Any()) return Fail(AudioRuleIssue.InvalidRule);
        var languages = rule.Languages?.ToArray() ?? [];
        var numbers = rule.Indices?.ToArray() ?? [];
        if (languages.Length > 26 || numbers.Length > 128 || numbers.Distinct().Count() != numbers.Length) return Fail(AudioRuleIssue.InvalidRule);
        if (rule.Mode == AudioRuleMode.Silent) return languages.Length == 0 && numbers.Length == 0 && rule.PrimaryIndex == null && rule.PrimaryLanguage == null ? new(Array.Empty<int>(), null, AudioRuleIssue.None) : Fail(AudioRuleIssue.InvalidRule);
        if (rule.Mode != AudioRuleMode.Languages && (languages.Length > 0 || rule.PrimaryLanguage != null) || rule.Mode != AudioRuleMode.Explicit && numbers.Length > 0) return Fail(AudioRuleIssue.InvalidRule);
        PruneAudioTrack[] selected;
        if (rule.Mode == AudioRuleMode.Languages) {
            var codes = languages.Select(Normalize).ToArray(); var primaryCode = Normalize(rule.PrimaryLanguage);
            if (codes.Length == 0 || codes.Any(x => x == null) || codes.Distinct().Count() != codes.Length || rule.PrimaryLanguage != null && (primaryCode == null || !codes.Contains(primaryCode))) return Fail(AudioRuleIssue.InvalidRule);
            // Untagged/unknown tracks need an explicit per-file decision; they might contain a requested language.
            if (tracks.Any(x => Normalize(x.Language) == null)) return Fail(AudioRuleIssue.UnknownLanguage);
            if (codes.Any(code => !tracks.Any(x => Normalize(x.Language) == code))) return Fail(AudioRuleIssue.MissingLanguage);
            selected = tracks.Where(x => codes.Contains(Normalize(x.Language))).ToArray();
        } else if (rule.Mode == AudioRuleMode.Explicit) {
            if (numbers.Any(index => !tracks.Any(x => x.Index == index))) return Fail(AudioRuleIssue.MissingTrack);
            selected = tracks.Where(x => numbers.Contains(x.Index)).ToArray();
        } else selected = tracks.ToArray();
        if (selected.Length == 0) return tracks.Count == 0 && rule.Mode == AudioRuleMode.All ? new(Array.Empty<int>(), null, AudioRuleIssue.None) : Fail(AudioRuleIssue.EmptySelection);
        int? primary;
        if (rule.PrimaryIndex is int index) {
            if (!selected.Any(x => x.Index == index) || rule.PrimaryLanguage != null) return Fail(AudioRuleIssue.InvalidRule);
            primary = index;
        } else {
            var candidates = rule.PrimaryLanguage != null ? selected.Where(x => Normalize(x.Language) == Normalize(rule.PrimaryLanguage)).ToArray() : selected.Where(x => x.IsDefault).ToArray();
            if (candidates.Length == 1) primary = candidates[0].Index;
            else if (candidates.Length == 0 && selected.Length == 1) primary = selected[0].Index;
            else return Fail(AudioRuleIssue.AmbiguousPrimary);
        }
        return new(Array.AsReadOnly(selected.Select(x => x.Index).ToArray()), primary, AudioRuleIssue.None);
    }
}
