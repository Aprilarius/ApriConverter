using System.Text.Json;
using System.Text.Json.Serialization;

namespace Apriconverter.Core;

/// <summary>Reusable encoding choices. Paths, trim and resource budgets belong to the current job.</summary>
public sealed record PresetSettings(int Format, string Encoder, int Quality, int? TargetMegabytes, bool DropSubtitles,
    string Resolution, string FrameRate, string Preset, bool Autopilot, bool ToneMapHdr, int? AudioTrack, bool MuteAudio,
    string? AudioSelection = null, int? AudioBitrateKbps = null, int? AudioChannels = null, bool PreserveHdr10 = false, string? AudioLanguages = null, string? AudioPrimaryLanguage = null, int? PrimaryAudioTrack = null)
{
    public static PresetSettings From(EncodeOptions options) => new(options.Format, options.Encoder, options.Quality,
        options.TargetMegabytes, options.DropSubtitles, options.Resolution, options.FrameRate, options.Preset,
        options.Autopilot, options.PreserveHdr10 ? false : options.ToneMapHdr ?? true, options.AudioTrack, options.MuteAudio, options.AudioLanguages == null ? options.AudioSelection : null, options.AudioBitrateKbps, options.AudioChannels, options.PreserveHdr10, options.AudioLanguages, options.AudioPrimaryLanguage, options.AudioLanguages == null ? options.PrimaryAudioTrack : null);

    public EncodeOptions ApplyTo(EncodeOptions context) => context with {
        Format = Format, StreamCopy = Format == 1, Encoder = Encoder, Quality = Quality,
        TargetMegabytes = TargetMegabytes, DropSubtitles = DropSubtitles, Resolution = Resolution,
        FrameRate = FrameRate, Preset = Preset, Autopilot = Autopilot, ToneMapHdr = ToneMapHdr,
        AudioTrack = AudioTrack, MuteAudio = MuteAudio, AudioSelection = AudioSelection, AudioBitrateKbps = AudioBitrateKbps, AudioChannels = AudioChannels, PreserveHdr10 = PreserveHdr10, AudioLanguages = AudioLanguages, AudioPrimaryLanguage = AudioPrimaryLanguage, PrimaryAudioTrack = PrimaryAudioTrack, AudioSourceIdentity = null, Sample = false
    };
    [JsonIgnore] public bool IsValid => Encoder is { Length: <= 128 } && Resolution is { Length: <= 80 }
        && FrameRate is { Length: <= 80 } && Preset is { Length: <= 80 }
        && EncodeRules.AreValidOptions(ApplyTo(new EncodeOptions(Path.GetTempPath())));
}

public sealed record EncodingPreset(Guid Id, string Name, PresetSettings Settings)
{
    public override string ToString() => Name;
}

public sealed record PresetCatalog(int Schema, IReadOnlyList<EncodingPreset> Presets);

/// <summary>Fail closed on an unknown or damaged library; never silently replace it with an empty catalog.</summary>
public sealed class PresetStore(string path)
{
    public const int MaximumCount = 200;
    public static string ValidateName(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length is < 1 or > 80 || trimmed.Any(char.IsControl))
            throw new ArgumentException("Название пресета: от 1 до 80 символов без управляющих знаков.");
        return trimmed;
    }
    private static void Validate(PresetCatalog catalog)
    {
        if (catalog is not { Schema: 1, Presets: not null } || catalog.Presets.Count > MaximumCount)
            throw new JsonException("Неподдерживаемая или слишком большая библиотека пресетов.");
        var ids = new HashSet<Guid>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in catalog.Presets) {
            if (item == null || item.Id == Guid.Empty || !ids.Add(item.Id) || item.Name == null
                || ValidateName(item.Name) != item.Name || !names.Add(item.Name) || item.Settings?.IsValid != true)
                throw new ArgumentException("Библиотека содержит некорректный или повторяющийся пресет.");
        }
    }
    public IReadOnlyList<EncodingPreset> Load()
    {
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 1_048_576) throw new JsonException("Библиотека пресетов превышает 1 МиБ.");
        var catalog = JsonSerializer.Deserialize<PresetCatalog>(stream) ?? throw new JsonException("Пустая библиотека пресетов.");
        Validate(catalog); return catalog.Presets;
    }
    public void Save(IReadOnlyList<EncodingPreset> presets)
    {
        var catalog = new PresetCatalog(1, presets); Validate(catalog);
        // Refuse to overwrite a damaged/unknown catalog even if this store is used without the UI coordinator.
        _ = Load();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temporary, JsonSerializer.Serialize(catalog, new JsonSerializerOptions { WriteIndented = true }));
            for (var attempt = 0; ; attempt++) {
                try { File.Move(temporary, path, true); break; }
                catch (IOException) when (attempt < 4) { Thread.Sleep(30); }
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static void ExportTo(string destinationPath, IReadOnlyList<EncodingPreset> presets)
    {
        if (string.IsNullOrWhiteSpace(destinationPath) || !Path.IsPathFullyQualified(destinationPath)
            || !Path.GetExtension(destinationPath).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Выберите путь .json для экспорта пресетов.");
        var catalog = new PresetCatalog(1, presets);
        Validate(catalog);
        var fullPath = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temporary, JsonSerializer.Serialize(catalog, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, fullPath, true);
        } finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static IReadOnlyList<EncodingPreset> ImportFrom(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !Path.IsPathFullyQualified(sourcePath) || !File.Exists(sourcePath))
            throw new FileNotFoundException("Файл пресетов не найден.", sourcePath);
        using var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 1_048_576) throw new JsonException("Библиотека пресетов превышает 1 МиБ.");
        var catalog = JsonSerializer.Deserialize<PresetCatalog>(stream) ?? throw new JsonException("Пустая библиотека пресетов.");
        Validate(catalog);
        return catalog.Presets;
    }
}
