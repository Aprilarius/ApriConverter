using System.Globalization;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public sealed record AudioTrackChoice(int? Index, string Label)
{
    public AudioTrackInfo? Metadata { get; init; }
    public override string ToString() => Label;
}

public partial class AudioSelectionItem(int index, string label, AudioTrackInfo? metadata = null) : ObservableObject
{
    public int Index { get; } = index;
    public string Label { get; } = label;
    public AudioTrackInfo? Metadata { get; } = metadata;
    [ObservableProperty] private bool isSelected;
}

/// <summary>A draft: editing never changes another file or the shared defaults until Apply.</summary>
public partial class FileOptionsEditor : ObservableObject, IDisposable
{
    private readonly MainViewModel owner;
    private bool disposed;
    private sealed record DraftSnapshot(int Format, int Mode, double Quality, string Target, string Start, string End, string Resolution,
        string FrameRate, string Preset, string? Encoder, bool DropSubtitles, bool ToneMapHdr, bool Autopilot, int? Audio, bool Mute, bool MultipleAudio, string AudioNumbers, string AudioBitrate, int AudioChannels, bool PreserveHdr10, bool LanguageRule, string Languages, string PreferredLanguage, int? PrimaryAudio);
    private DraftSnapshot? baseline;
    private DraftSnapshot CaptureDraft() => new(Format, Mode, Quality, Target, Start, End, Resolution, FrameRate, Preset, Encoder?.Id, DropSubtitles, ToneMapHdr, Autopilot, AudioChoice?.Index, MuteAudio, UseMultipleAudio, AudioNumbers, AudioBitrateChoice, AudioChannelsChoice, PreserveHdr10, UseLanguageRule, LanguageCodes, PreferredLanguage, PrimaryAudioChoice?.Index);
    public bool IsDirty => baseline != null && CaptureDraft() != baseline;
    [ObservableProperty] private bool isInline;
    public double EditorMaxHeight => IsInline ? double.PositiveInfinity : 520;
    partial void OnIsInlineChanged(bool value) => OnPropertyChanged(nameof(EditorMaxHeight));
    public string ApplyLabel => Item == null ? "Применить общие" : "Применить к файлу";
    public string DraftLabel => IsDirty ? "Черновик · есть неприменённые изменения" : "Применённые параметры";
    public double ForecastFontSize => IsSizeMode || !IsTranscoding ? 32 : 20;
    public string SourceSizeLabel => Item == null ? "Цель на каждый файл без своего профиля" : "Исходный размер: " + Item.Media.Size;
    public string ForecastValue => !IsTranscoding ? Item == null ? "Размер исходника" : "≈ " + Item.Media.Size
        : IsSizeMode ? int.TryParse(Target, out var mb) && mb > 0 ? "≈ " + MediaInfo.FormatBytes(mb * 1_000_000L) : "Введите размер"
        : "Размер после обработки";
    public string ForecastChange {
        get {
            if (!IsSizeMode || Item == null || Item.Media.Bytes <= 0 || !int.TryParse(Target, out var mb) || mb <= 0) return "Точный вес будет известен после обработки";
            var change = (1 - mb * 1_000_000d / Item.Media.Bytes) * 100;
            return $"≈ {Math.Abs(change):0.#}% {(change >= 0 ? "меньше" : "больше")} · по целевому размеру";
        }
    }
    public string TrimSummary {
        get {
            if (Item == null) return "Выберите файл для просмотра диапазона";
            try {
                var raw = BuildRaw(ignoreTarget: true); var duration = EncodeRules.Duration(Item.Media, raw);
                return $"{MediaInfo.FormatDuration(raw.Start)}–{MediaInfo.FormatDuration(raw.End ?? Item.Media.Duration)} · "
                    + (raw.Start == 0 && (raw.End == null || raw.End == Item.Media.Duration) ? "весь файл" : EncodeRules.Number(duration) + " с");
            } catch (ArgumentException) { return "Проверьте начало и конец диапазона"; }
        }
    }
    public QueueItem? Item { get; }
    public string Title => Item == null ? "Общие параметры" : "Параметры файла";
    public string Context => Item?.Name ?? "Для файлов без собственного профиля";
    public string[] Formats => owner.Formats;
    public string[] Modes => owner.Modes;
    public string[] Resolutions => owner.Resolutions;
    public string[] FrameRates => owner.FrameRates;
    public string[] Presets => owner.Presets;
    public System.Collections.ObjectModel.ObservableCollection<EncoderChoice> Encoders => owner.Encoders;
    public bool IsIdle => !disposed && owner.IsIdle;
    public bool HasItem => Item != null;
    public System.Collections.ObjectModel.ObservableCollection<AudioTrackChoice> AudioChoices { get; }
    [ObservableProperty] private AudioTrackChoice? audioChoice;
    [ObservableProperty] private bool muteAudio;
    [ObservableProperty] private bool useLanguageRule;
    [ObservableProperty] private string languageCodes = "ru,en";
    [ObservableProperty] private string preferredLanguage = "";
    [ObservableProperty] private AudioTrackChoice? primaryAudioChoice;
    partial void OnUseLanguageRuleChanged(bool value) { if (value) MuteAudio = false; }
    public bool CanChooseManualAudio => CanChooseAudio && !UseLanguageRule;
    public string AudioRuleSummary { get { try {
        if (!UseLanguageRule) return "";
        if (Item == null) return $"Языки: {LanguageCodes} · основной: {(string.IsNullOrWhiteSpace(PreferredLanguage) ? "—" : PreferredLanguage)}";
        var resolved = EncodeRules.ResolveAudioOptions(Item.Media, BuildRaw(ignoreTarget: true));
        return $"Аудио №{string.Join(", ", EncodeRules.SelectedAudioIndices(Item.Media, resolved).Select(x => x + 1))} · основная №{resolved.PrimaryAudioTrack + 1}";
    } catch (ArgumentException error) { return error.Message; } } }
    [ObservableProperty] private bool useMultipleAudio;
    [ObservableProperty] private string audioNumbers = "";
    [ObservableProperty] private string audioBitrateChoice = "По умолчанию";
    [ObservableProperty] private int audioChannelsChoice;
    private bool loadingAudioSelection;
    public System.Collections.ObjectModel.ObservableCollection<AudioSelectionItem> AudioSelectionItems { get; } = [];
    public string[] AudioBitrateChoices { get; private set; } = ["По умолчанию", "32 кбит/с", "64 кбит/с", "96 кбит/с", "128 кбит/с", "192 кбит/с", "256 кбит/с", "320 кбит/с"];
    public string[] AudioChannelChoices { get; } = ["Исходные (где поддерживается)", "Моно", "Стерео"];
    public bool CanChooseAudio => IsTranscoding && (!IsVideo || !MuteAudio);
    public bool CanChooseSingleAudio => CanChooseManualAudio && (!IsVideo || !UseMultipleAudio);
    public bool ShowAudioSelection => CanAdjustVideo && UseMultipleAudio && !UseLanguageRule;
    public bool CanSetAudioBitrate => CanChooseAudio && Format is not (9 or 10);
    public string AudioHint => !IsVideo ? "По умолчанию извлекается первая дорожка. Удаление звука применяется только к видео."
        : MuteAudio ? "Видео будет сохранено без аудиодорожек."
        : "По умолчанию сохраняются все дорожки. Выбранный набор сохраняется в порядке исходника. MP3/AVI поддерживают не более двух каналов; WAV/FLAC не используют целевой битрейт.";
    [ObservableProperty] private int format;
    [ObservableProperty] private int mode;
    [ObservableProperty] private double quality;
    [ObservableProperty] private string target = "100";
    [ObservableProperty] private string start = "0";
    [ObservableProperty] private string end = "";
    [ObservableProperty] private string resolution = "Same as source";
    [ObservableProperty] private string frameRate = "Same as source";
    [ObservableProperty] private string preset = "Balanced";
    [ObservableProperty] private EncoderChoice? encoder;
    [ObservableProperty] private bool dropSubtitles;
    [ObservableProperty] private bool toneMapHdr = true;
    [ObservableProperty] private bool preserveHdr10;
    partial void OnPreserveHdr10Changed(bool value) { if (value) ToneMapHdr = false; }
    [ObservableProperty] private bool autopilot;
    [ObservableProperty] private string error = "";
    public bool IsVideo => !UnifiedMediaEngine.IsAudioFormat(Format);
    public bool IsTranscoding => Format != 1;
    public bool IsSizeMode => IsVideo && IsTranscoding && !UnifiedMediaEngine.IsAnimatedFormat(Format) && Mode == 1;
    public bool IsQualityMode => IsVideo && IsTranscoding && (UnifiedMediaEngine.IsAnimatedFormat(Format) || Mode == 0);
    public bool CanAdjustVideo => IsVideo && IsTranscoding;
    private bool Advanced => EncodeRules.UsesExtendedPipeline(Format, Resolution, FrameRate, Preset, Autopilot);
    public bool IsEncoderFixed => PreserveHdr10;
    public string EncoderNote => PreserveHdr10 ? "HDR10 · HEVC/AV1 10-bit · только CPU; HLG и Dolby Vision не поддерживаются"
        : IsSizeMode && !Advanced && (Encoder?.Id == "libx264" || Encoder == null)
        ? "CPU · два прохода для точного размера (до +5%)"
        : IsSizeMode && !Advanced
            ? "GPU · однопроходный VBR. Размер приблизительный (точность ниже, чем у двух проходов CPU)."
            : IsSizeMode && Advanced
                ? "Однопроходный битрейт · цель приблизительная"
                : "При недоступном GPU используется CPU fallback";
    public bool CanSample => HasItem && IsTranscoding && IsIdle;
    public bool HasError => Error.Length != 0;
    public string QualityLabel => $"CRF {Quality:0} · меньше число — выше качество";
    public double Minimum => Item == null ? 1 : MinimumForItem();
    public double Maximum => Math.Min(int.MaxValue, Math.Max(Minimum + 1, Math.Max(Item?.Media.Bytes / 1_000_000d ?? 1000, int.TryParse(Target, out var mb) ? mb : 100)));
    public double SliderValue { get => int.TryParse(Target, out var value) ? Math.Clamp(value, Minimum, Maximum) : Minimum; set { if (double.IsFinite(value)) Target = Math.Clamp(Math.Round(value), Minimum, Maximum).ToString("0", CultureInfo.InvariantCulture); } }
    public string Savings => Item == null ? "Цель задаётся на каждый файл" : int.TryParse(Target, out var mb) && mb > 0 ? $"{Item.Media.Size} → ≈ {MediaInfo.FormatBytes(mb * 1_000_000L)}" : "Введите размер в мегабайтах";
    public event EventHandler? CloseRequested;
    private static int? DraftAudioTrack(int format, int? legacy, string? selection) =>
        UnifiedMediaEngine.IsAudioFormat(format) && EncodeRules.ParseAudioSelection(selection) is { Length: 1 } selected ? selected[0] : legacy;
    public FileOptionsEditor(MainViewModel owner, QueueItem? item, EncodeOptions options)
    {
        this.owner = owner; Item = item;
        var choices = new List<AudioTrackChoice> { new(null, "По умолчанию") };
        if (item != null) {
            for (var index = 0; index < item.Media.AudioTracks; index++) {
                var track = item.Media.AudioStreams.FirstOrDefault(t => t.Index == index);
                var parts = track == null ? [] : new[] { track.Language, track.Title, track.Codec.ToUpperInvariant(), track.ChannelLayout.Length > 0 ? track.ChannelLayout : track.Channels > 0 ? $"{track.Channels} кан." : "" }
                    .Where(text => !string.IsNullOrWhiteSpace(text));
                choices.Add(new(index, $"№{index + 1}" + (parts.Any() ? " · " + string.Join(" · ", parts) : " · Аудиодорожка")) { Metadata = track });
            }
        } else choices.Add(new(0, "Первая аудиодорожка"));
        var effectiveAudio = DraftAudioTrack(options.Format, options.AudioTrack, options.AudioSelection);
        if (effectiveAudio is int selected && !choices.Any(choice => choice.Index == selected))
            choices.Add(new(selected, $"№{(long)selected + 1} · Проверьте наличие дорожки"));
        AudioChoices = new(choices);
        foreach (var choice in choices.Where(choice => choice.Index != null)) AddAudioSelectionItem(choice.Index!.Value, choice.Label);
        AudioChoice = choices.First(choice => choice.Index == effectiveAudio); MuteAudio = options.MuteAudio;
        LoadAudioSettings(options.AudioSelection, options.AudioBitrateKbps, options.AudioChannels);
        UseLanguageRule = options.AudioLanguages != null; LanguageCodes = options.AudioLanguages ?? "ru,en"; PreferredLanguage = options.AudioPrimaryLanguage ?? ""; PrimaryAudioChoice = AudioChoices.FirstOrDefault(x => x.Index == options.PrimaryAudioTrack) ?? AudioChoices[0];
        Format = options.Format; Mode = options.TargetMegabytes == null ? 0 : 1; Quality = options.Quality;
        Start = EncodeRules.Number(options.Start); End = options.End is double end ? EncodeRules.Number(end) : "";
        Resolution = options.Resolution; FrameRate = options.FrameRate; Preset = options.Preset; DropSubtitles = options.DropSubtitles; ToneMapHdr = options.ToneMapHdr ?? true; PreserveHdr10 = options.PreserveHdr10; Autopilot = options.Autopilot;
        Encoder = owner.Encoders.FirstOrDefault(e => e.Id == options.Encoder) ?? owner.Encoders[0];
        Target = (options.TargetMegabytes ?? (item == null ? 100 : Math.Max((int)Minimum, (int)Math.Min(int.MaxValue, Math.Ceiling(item.Media.Bytes * .6 / 1_000_000))))).ToString(CultureInfo.InvariantCulture);
        baseline = CaptureDraft();
        PropertyChanged += (_, e) => {
            if (e.PropertyName is nameof(Format) or nameof(Mode) or nameof(Quality) or nameof(Target) or nameof(Start) or nameof(End) or nameof(Resolution) or nameof(FrameRate) or nameof(Preset) or nameof(Autopilot) or nameof(ToneMapHdr) or nameof(PreserveHdr10) or nameof(AudioChoice) or nameof(MuteAudio) or nameof(Encoder) or nameof(DropSubtitles) or nameof(UseMultipleAudio) or nameof(AudioNumbers) or nameof(AudioBitrateChoice) or nameof(AudioChannelsChoice) or nameof(UseLanguageRule) or nameof(LanguageCodes) or nameof(PreferredLanguage) or nameof(PrimaryAudioChoice)) {
                Error = "";
                foreach (var name in new[] { nameof(IsDirty), nameof(AudioRuleSummary), nameof(CanChooseManualAudio), nameof(DraftLabel), nameof(ForecastValue), nameof(ForecastChange), nameof(TrimSummary), nameof(ForecastFontSize) }) OnPropertyChanged(name);
                foreach (var name in new[] { nameof(IsVideo), nameof(IsTranscoding), nameof(IsSizeMode), nameof(IsQualityMode), nameof(CanAdjustVideo), nameof(IsEncoderFixed), nameof(EncoderNote), nameof(CanSample), nameof(QualityLabel), nameof(Minimum), nameof(Maximum), nameof(SliderValue), nameof(Savings), nameof(CanChooseAudio), nameof(AudioHint), nameof(CanChooseSingleAudio), nameof(ShowAudioSelection), nameof(CanSetAudioBitrate) }) OnPropertyChanged(name);
            }
        };
        owner.PropertyChanged += OwnerChanged;
    }
    private void AddAudioSelectionItem(int index, string label)
    {
        var item = new AudioSelectionItem(index, label, AudioChoices.FirstOrDefault(choice => choice.Index == index)?.Metadata);
        item.PropertyChanged += (_, e) => { if (!loadingAudioSelection && e.PropertyName == nameof(AudioSelectionItem.IsSelected)) AudioNumbers = string.Join(", ", AudioSelectionItems.Where(row => row.IsSelected).OrderBy(row => row.Index).Select(row => row.Index + 1)); };
        AudioSelectionItems.Add(item);
    }
    private void LoadAudioSettings(string? selection, int? bitrate, int? channels)
    {
        var selected = EncodeRules.ParseAudioSelection(selection) ?? [];
        loadingAudioSelection = true;
        try {
            foreach (var index in selected.Where(index => !AudioSelectionItems.Any(row => row.Index == index))) AddAudioSelectionItem(index, $"№{(long)index + 1} · Проверьте наличие дорожки");
            foreach (var item in AudioSelectionItems) item.IsSelected = selected.Contains(item.Index);
            AudioNumbers = string.Join(", ", selected.Select(index => (long)index + 1)); UseMultipleAudio = selection != null;
            var bitrateLabel = bitrate is int kbps ? kbps.ToString(CultureInfo.InvariantCulture) + " кбит/с" : "По умолчанию";
            if (!AudioBitrateChoices.Contains(bitrateLabel)) { AudioBitrateChoices = [.. AudioBitrateChoices, bitrateLabel]; OnPropertyChanged(nameof(AudioBitrateChoices)); }
            AudioBitrateChoice = bitrateLabel; AudioChannelsChoice = channels ?? 0;
        } finally { loadingAudioSelection = false; }
    }
    private string? BuildAudioSelection()
    {
        if (!IsVideo || !UseMultipleAudio || MuteAudio && string.IsNullOrWhiteSpace(AudioNumbers)) return null;
        var indices = AudioNumbers.Split(',').Select(part => int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value - 1 : throw new ArgumentException("Укажите номера аудиодорожек начиная с 1, через запятую."));
        return string.Join(',', EncodeRules.ParseAudioSelection(string.Join(',', indices))!);
    }
    private double MinimumForItem()
    {
        try { var raw = BuildRaw(ignoreTarget: true); var duration = EncodeRules.Duration(Item!.Media, raw with { TargetMegabytes = null, Sample = false }); return EncodeRules.MinimumTargetMegabytes(duration, EncodeRules.OutputAudioTracks(Item.Media, raw), EncodeRules.AudioBitrate(raw)); }
        catch (ArgumentException) { return 1; }
    }
    public void LoadPreset(PresetSettings settings)
    {
        Format = settings.Format; Mode = settings.TargetMegabytes == null ? 0 : 1;
        Quality = settings.Quality; Target = (settings.TargetMegabytes ?? 100).ToString(CultureInfo.InvariantCulture);
        Resolution = settings.Resolution; FrameRate = settings.FrameRate; Preset = settings.Preset;
        Encoder = owner.Encoders.FirstOrDefault(item => item.Id == settings.Encoder) ?? owner.Encoders[0];
        DropSubtitles = settings.DropSubtitles; ToneMapHdr = settings.ToneMapHdr; PreserveHdr10 = settings.PreserveHdr10; Autopilot = settings.Autopilot;
        var effectiveAudio = DraftAudioTrack(settings.Format, settings.AudioTrack, settings.AudioSelection);
        if (!AudioChoices.Any(item => item.Index == effectiveAudio))
            AudioChoices.Add(new(effectiveAudio, $"№{(long)effectiveAudio! + 1} · Проверьте наличие дорожки"));
        AudioChoice = AudioChoices.First(item => item.Index == effectiveAudio); MuteAudio = settings.MuteAudio;
        LoadAudioSettings(settings.AudioSelection, settings.AudioBitrateKbps, settings.AudioChannels);
        UseLanguageRule = settings.AudioLanguages != null; LanguageCodes = settings.AudioLanguages ?? "ru,en"; PreferredLanguage = settings.AudioPrimaryLanguage ?? ""; PrimaryAudioChoice = AudioChoices.FirstOrDefault(x => x.Index == settings.PrimaryAudioTrack) ?? AudioChoices[0];
    }
    private EncodeOptions BuildRaw(bool ignoreTarget = false)
    {
        static double Number(string value) => double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && double.IsFinite(result) ? result : throw new ArgumentException("Обрезка: укажите время в секундах числом.");
        int? size = null;
        if (IsSizeMode && !ignoreTarget) { if (!int.TryParse(Target, out var parsed) || parsed <= 0) throw new ArgumentException("Укажите положительный целый размер в мегабайтах."); size = parsed; }
        return new(owner.OutputFolder, Encoder?.Id ?? "libx264", (int)Math.Round(Quality), size, Format == 1 ? 0 : Number(Start),
            Format == 1 || string.IsNullOrWhiteSpace(End) ? null : Number(End), Format == 1, DropSubtitles, false, Format, Resolution, FrameRate, Preset, Autopilot, PreserveHdr10 ? false : ToneMapHdr,
            UseLanguageRule ? null : AudioChoice?.Index, !UseLanguageRule && MuteAudio, UseLanguageRule ? null : BuildAudioSelection(), IsTranscoding && Format is not (9 or 10) && !string.IsNullOrWhiteSpace(AudioBitrateChoice) && AudioBitrateChoice != "По умолчанию" ? int.TryParse(AudioBitrateChoice.Split(' ')[0], out var kbps) ? kbps : throw new ArgumentException("Проверьте аудиобитрейт.") : null,
            AudioChannelsChoice == 0 ? null : AudioChannelsChoice, PreserveHdr10, UseLanguageRule ? EncodeRules.CanonicalAudioLanguages(LanguageCodes) : null,
            UseLanguageRule && !string.IsNullOrWhiteSpace(PreferredLanguage) ? AudioLanguageResolver.Normalize(PreferredLanguage) ?? throw new ArgumentException("Проверьте языковые коды.") : null,
            !UseLanguageRule && !MuteAudio ? PrimaryAudioChoice?.Index : null);
    }
    public EncodeOptions BuildOptions()
    {
        var options = BuildRaw();
        if (!EncodeRules.AreValidOptions(options)) throw new ArgumentException("Проверьте параметры экспорта.");
        if (Item is { } item) {
            EncodeRules.EnsureAudioAllowed(item.Media, options);
            var duration = EncodeRules.Duration(item.Media, options);
            if (IsSizeMode && options.TargetMegabytes is int mb) EncodeRules.TargetVideoBitrate(mb, duration, EncodeRules.OutputAudioTracks(item.Media, options), EncodeRules.AudioBitrate(options));
            if (item.Media.IsAudioOnly && IsVideo) throw new ArgumentException("Для аудиофайла выберите аудиоформат.");
            if (!IsVideo && item.Media.AudioTracks == 0) throw new ArgumentException("В этом файле нет аудиодорожки.");
            EncodeRules.EnsureHdrAllowed(item.Media, options);
        }
        return options;
    }
    [RelayCommand] private void Apply()
    {
        if (disposed) return;
        try { owner.CommitOptions(Item, BuildOptions()); CloseRequested?.Invoke(this, EventArgs.Empty); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Error = e.Message; }
    }
    [RelayCommand] private void Reset()
    {
        if (disposed || Item == null) return; owner.ResetFileOptions(Item); CloseRequested?.Invoke(this, EventArgs.Empty);
    }
    [RelayCommand] private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
    [RelayCommand] private async Task SampleAsync()
    {
        if (disposed || Item == null || !owner.IsIdle) return;
        try {
            var options = BuildOptions();
            // An inline sample uses the draft without applying or discarding it.
            if (!IsInline) CloseRequested?.Invoke(this, EventArgs.Empty);
            await owner.SampleFileAsync(Item, options);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Error = e.Message; }
    }
    partial void OnEncoderChanged(EncoderChoice? value) => OnPropertyChanged(nameof(EncoderNote));
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));
    private void OwnerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(MainViewModel.IsBusy)) { OnPropertyChanged(nameof(IsIdle)); OnPropertyChanged(nameof(CanSample)); } }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; owner.PropertyChanged -= OwnerChanged;
        OnPropertyChanged(nameof(IsIdle)); OnPropertyChanged(nameof(CanSample));
    }
}


