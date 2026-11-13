using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;

namespace Apriconverter.Desktop;

public sealed record AppLanguage(string Code, string NativeName)
{
    public override string ToString() => NativeName;
}

/// <summary>Presentation only: persisted options, process arguments and media metadata stay unchanged.</summary>
public sealed class UiText : INotifyPropertyChanged
{
    public static UiText Current { get; } = new();
    public static IReadOnlyList<AppLanguage> Languages { get; } = [new("ru", "Русский"), new("en", "English"), new("az", "Azərbaycanca"), new("it", "Italiano"), new("de", "Deutsch")];
    private sealed record Entry(string Source, string En, string Az, string It, string De, int[]? TranslateArguments, string? Ru);
    private sealed record Pattern(Regex Match, string Source, string Target, int[] TranslateArguments);
    private static readonly Entry[] Entries = Load();
    private readonly ConcurrentDictionary<string, string> cache = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, string> translations = new Dictionary<string, string>();
    private IReadOnlyDictionary<string, string> fragments = new Dictionary<string, string>();
    private Pattern[] patterns = [];
    public string LanguageCode { get; private set; } = "ru";
    public int Revision { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public static string ResourceKey(string source) => "Text." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..16];
    public static string T(string source) => Current.Translate(source);
    public static IReadOnlyList<string> Sources => Entries.Select(x => x.Source).ToArray();
    private static Entry[] Load()
    {
        var assembly = typeof(UiText).Assembly;
        var name = assembly.GetManifestResourceNames().Single(x => x.EndsWith(".Assets.Localization.messages.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Missing embedded localization catalog.");
        return JsonSerializer.Deserialize<Entry[]>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Invalid localization catalog.");
    }
    public void SetLanguage(string code)
    {
        code = Languages.Any(x => x.Code == code) ? code : "ru";
        LanguageCode = code;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(code);
        translations = Entries.ToDictionary(x => x.Source, x => code switch { "en" => x.En, "az" => x.Az, "it" => x.It, "de" => x.De, _ => x.Ru ?? x.Source }, StringComparer.Ordinal);
        fragments = Entries.Where(x => !Regex.IsMatch(x.Source, @"\{\d+\}"))
            .GroupBy(x => Fragment(x.Source), StringComparer.Ordinal)
            .Where(group => group.Key.Length > 0)
            .ToDictionary(group => group.Key, group => Fragment(translations[group.First().Source]), StringComparer.Ordinal);
        patterns = Entries.Where(x => Regex.IsMatch(x.Source, @"\{\d+\}")).OrderByDescending(x => Regex.Replace(x.Source, @"\{\d+\}", "").Length)
            .Select(x => new Pattern(new Regex(TemplateExpression(x.Source),
                RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(50)), x.Source, translations[x.Source], x.TranslateArguments ?? [])).ToArray();
        cache.Clear(); Revision++;
        ApplyResources();
        PropertyChanged?.Invoke(this, new(nameof(Revision)));
        PropertyChanged?.Invoke(this, new(nameof(LanguageCode)));
    }
    private static string Fragment(string value) => value.Trim().TrimStart('·', '→').TrimStart();
    private static string TemplateExpression(string source)
    {
        var result = new StringBuilder("^"); var start = 0;
        foreach (Match slot in Regex.Matches(source, @"\{(\d+)\}")) {
            result.Append(Regex.Escape(source[start..slot.Index]));
            result.Append("(?<p").Append(slot.Groups[1].Value).Append(">.*?)");
            start = slot.Index + slot.Length;
        }
        return result.Append(Regex.Escape(source[start..])).Append('$').ToString();
    }
    public void ApplyResources()
    {
        if (Application.Current is not { } app) return;
        foreach (var entry in Entries) app.Resources[ResourceKey(entry.Source)] = translations.TryGetValue(entry.Source, out var value) ? value : entry.Source;
    }
    public string Translate(string source)
    {
        if (string.IsNullOrEmpty(source)) return source;
        if (LanguageCode == "ru") return translations.TryGetValue(source, out var russian) ? russian : source;
        if (cache.TryGetValue(source, out var cached)) return cached;
        var translated = TranslateCore(source, 0);
        if (cache.Count > 2048) cache.Clear();
        cache[source] = translated;
        return translated;
    }
    private string TranslateCore(string source, int depth)
    {
        if (translations.TryGetValue(source, out var exact)) return exact;
        if (fragments.TryGetValue(source, out var fragment)) return fragment;
        var option = OptionLabelConverter.RussianLabel(source);
        if (option != source && option != null && translations.TryGetValue(option, out var optionText)) return optionText;
        if (depth > 3 || source.Length > 32768) return source;
        foreach (var pattern in patterns) {
            var match = pattern.Match.Match(source); if (!match.Success) continue;
            return Regex.Replace(pattern.Target, @"\{(\d+)\}", m => {
                var value = match.Groups["p" + m.Groups[1].Value].Value;
                // Only exact application tokens recurse. Filenames/paths are never localized.
                return pattern.TranslateArguments.Contains(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) ? TranslateCore(value, depth + 1) : value;
            });
        }
        // Composite readouts contain stable separators; preserve unknown data verbatim.
        var parts = Regex.Split(source, @"(\s+·\s+|\s+→\s+)");
        if (parts.Length > 1) return string.Concat(parts.Select((part, i) => i % 2 == 0 ? TranslateCore(part, depth + 1) : part));
        var colon = source.IndexOf(": ", StringComparison.Ordinal);
        if (colon >= 0) {
            var head = source[..colon]; var tail = source[(colon + 2)..];
            return (translations.TryGetValue(head + ": ", out var prefix) ? prefix : head + ": ") + TranslateCore(tail, depth + 1);
        }
        return source;
    }
}

public sealed class LanguagePreferences(string directory)
{
    private sealed record Settings(int Schema, string Language);
    private string PathName => Path.Combine(directory, "language.json");
    public string Load()
    {
        try {
            if (!File.Exists(PathName) || new FileInfo(PathName).Length > 4096) return "ru";
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathName));
            return settings is { Schema: 1 } && UiText.Languages.Any(x => x.Code == settings.Language) ? settings.Language : "ru";
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return "ru"; }
    }
    public void Save(string code)
    {
        if (!UiText.Languages.Any(x => x.Code == code)) throw new ArgumentException("Unsupported interface language.", nameof(code));
        if (File.Exists(PathName)) {
            if (new FileInfo(PathName).Length > 4096) throw new IOException("Настройки языка слишком велики; существующие данные сохранены.");
            try { if (JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathName)) is not { Schema: 1 }) throw new IOException("Неизвестная версия настроек языка; существующие данные сохранены."); }
            catch (JsonException error) { throw new IOException("Настройки языка повреждены; существующие данные сохранены.", error); }
        }
        Directory.CreateDirectory(directory);
        var temporary = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temporary, JsonSerializer.Serialize(new Settings(1, code))); File.Move(temporary, PathName, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
