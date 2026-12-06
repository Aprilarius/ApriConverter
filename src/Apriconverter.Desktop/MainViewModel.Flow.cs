using System.ComponentModel;
using Avalonia.Media.Imaging;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    [ObservableProperty] private bool isPreviewOpen;
    [ObservableProperty] private FileOptionsEditor? activeEditor;
    public bool HasQueue => Files.Count != 0;
    public string FlowCount => Files.Count.ToString();
    public string FlowAction => $"{(IsCompressionWorkspace ? "Сжать" : "Конвертировать")} · {Files.Count}";
    public bool IsConversionTask => !IsCompressionWorkspace;
    public string CompressionHint
    {
        get
        {
            var hint = !EncodeRules.UsesExtendedPipeline(SelectedFormat, Resolution, FrameRate, Preset, Autopilot)
                ? (IsGpuVbr
                    ? "GPU · однопроходный VBR. Размер приблизительный; точность ниже, чем у двух проходов CPU."
                    : "Сжатие MP4 · H.264 выполняется в 2 прохода на CPU (допуск размера до +5%).")
                : "Цель приблизительная (однопроходный битрейт); итоговый размер появится после экспорта.";
            return Files.Any(f => f.Profile != null) ? hint + " Собственные профили файлов сохраняются." : hint;
        }
    }
    [CommunityToolkit.Mvvm.Input.RelayCommand] private void EnterCompression()
    {
        if (IsBusy) return;
        if (!IsVideoOutput || !IsTranscoding) SelectedFormat = 0;
        SelectedMode = 1;
    }
    [CommunityToolkit.Mvvm.Input.RelayCommand] private void EnterConversion() { if (!IsBusy) SelectedMode = 0; }
    public string FlowScope => Files.Any(f => f.Profile != null) ? "для файлов без своего профиля" : "для всех файлов";
    public string FlowSummary { get; private set; } = "Добавьте видео или аудио";
    public string OutputFolderDisplay => OutputFolder;
    public bool FlowCanStart => HasQueue && IsIdle && !HasFlowValidationError && !HasInspectorChanges;
    public bool HasFlowValidationError => FlowValidationError.Length != 0;
    public bool HasSubtitleWarning => SubtitleWarningCount > 0;
    public bool ShowSubtitleActions => HasSubtitleWarning && IsIdle;
    public int SubtitleWarningCount
    {
        get
        {
            if (!HasQueue) return 0;
            try
            {
                var defaults = Options(false);
                return Files.Count(item => {
                    var own = EffectiveOptions(item, defaults);
                    return !own.StreamCopy && !UnifiedMediaEngine.IsAudioFormat(own.Format) && !UnifiedMediaEngine.IsAnimatedFormat(own.Format) && item.Media.SubtitleTracks > 0 && !own.DropSubtitles;
                });
            }
            catch (ArgumentException) { return 0; }
        }
    }
    public string FlowValidationError => ValidateExportQueue(Files.ToArray());
    private string ValidateExportQueue(IReadOnlyList<QueueItem> items)
    {
            if (items.Count == 0) return "";
            string? name = null;
            try {
                var defaults = Options(false);
                foreach (var item in items) {
                    name = item.Name;
                    var own = EffectiveOptions(item, defaults);
                    EncodeRules.EnsureAudioAllowed(item.Media, own);
                    var duration = EncodeRules.Duration(item.Media, own);
                    if (!own.StreamCopy && !UnifiedMediaEngine.IsAudioFormat(own.Format) && !UnifiedMediaEngine.IsAnimatedFormat(own.Format))
                    {
                        if (own.TargetMegabytes is int mb) EncodeRules.TargetVideoBitrate(mb, duration, EncodeRules.OutputAudioTracks(item.Media, own), EncodeRules.AudioBitrate(own));
                        EncodeRules.EnsureHdrAllowed(item.Media, own);
                    }
                }
                var subtitleCount = items.Count(item => { var own = EffectiveOptions(item, defaults); return !own.StreamCopy && !UnifiedMediaEngine.IsAudioFormat(own.Format) && !UnifiedMediaEngine.IsAnimatedFormat(own.Format) && item.Media.SubtitleTracks > 0 && !own.DropSubtitles; });
                if (subtitleCount > 0)
                {
                    return subtitleCount == 1
                        ? "В видео есть дорожка субтитров. Перекодирование её исключит: подтвердите исключение или выберите MKV."
                        : $"В {subtitleCount} видео есть субтитры. Перекодирование их исключит: подтвердите исключение или выберите MKV.";
                }
                var freeSpace = GetAvailableFreeSpace(OutputFolder);
                if (freeSpace is long available)
                {
                    long estimatedRequired = 0;
                    long maxPendingBytes = 0;
                    foreach (var item in items)
                    {
                        if (!IsPendingExport(item, defaults)) continue;
                        var own = EffectiveOptions(item, defaults);
                        var estimatedItem = own.StreamCopy
                            ? item.Media.Bytes
                            : own.TargetMegabytes is int mb
                                ? mb * 1_000_000L
                                : Math.Max(50_000_000L, (long)(item.Media.Bytes * 0.8));
                        estimatedRequired += estimatedItem;
                        if (estimatedItem > maxPendingBytes) maxPendingBytes = estimatedItem;
                    }
                    if (estimatedRequired > 0)
                    {
                        long totalNeeded = estimatedRequired + maxPendingBytes;
                        if (available < 100_000_000L)
                            return $"На целевом диске критически мало места ({MediaInfo.FormatBytes(available)}). Освободите место для продолжения.";
                        if (available < totalNeeded && available < 2_000_000_000L)
                            return $"На целевом диске мало места ({MediaInfo.FormatBytes(available)}). Ориентировочно требуется {MediaInfo.FormatBytes(totalNeeded)}.";
                    }
                }
                return "";
            } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return (name == null ? "Общие параметры: " : name + ": ") + e.Message; }

    }
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void AcceptDropSubtitles()
    {
        if (released || IsBusy) return;
        AllowDropSubtitles = true;
        foreach (var item in Files)
        {
            if (item.Profile is { } profile && !profile.DropSubtitles)
            {
                item.Profile = profile with { DropSubtitles = true };
                item.RefreshProfile();
            }
        }
        RefreshSizes();
        RefreshFlow();
        SaveQueue(); RefreshCleanInspector();
        Status = "Субтитры будут исключены при перекодировании видео.";
    }
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void SwitchToMkvRemux()
    {
        if (released || IsBusy) return;
        SelectedFormat = 1;
        foreach (var item in Files)
        {
            if (item.Profile is { } profile)
            {
                item.Profile = profile with { Format = 1, StreamCopy = true, Start = 0, End = null };
                item.RefreshProfile();
            }
        }
        RefreshSizes();
        RefreshFlow();
        SaveQueue(); RefreshCleanInspector();
        Status = "Выбран MKV без перекодирования: все дорожки и субтитры сохранятся без изменений.";
    }
    private static long? GetAvailableFreeSpace(string folder)
    {
        try {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            var fullPath = Path.GetFullPath(folder);
            var root = Path.GetPathRoot(fullPath);
            if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady) return drive.AvailableFreeSpace;
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }
    public void OpenPreview(QueueItem item)
    {
        if (released || !Files.Contains(item)) return;
        SelectedFile = item; if (!ReferenceEquals(SelectedFile, item)) return; WorkspaceSection = 2; IsPreviewOpen = true;
    }
    public async Task ClosePreviewAsync() { IsPreviewOpen = false; if (WorkspaceSection == 2) WorkspaceSection = 0; await Preview.StopCommand.ExecuteAsync(null); }
    private void InitializeFlow()
    {
        Preview.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(PreviewViewModel.IsResult) or nameof(PreviewViewModel.IsSample)) OnPropertyChanged(nameof(PreviewTrimSummary)); };
        Files.CollectionChanged += (_, e) => {
            if (e.OldItems != null && e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Move)
                foreach (QueueItem item in e.OldItems) { item.PropertyChanged -= FlowItemChanged; item.QueueThumbnail = null; }
            if (e.NewItems != null && e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Move)
                foreach (QueueItem item in e.NewItems) item.PropertyChanged += FlowItemChanged;
            RefreshFlow();
        };
        PropertyChanged += (_, e) => {
            if (e.PropertyName is nameof(SelectedFormat) or nameof(SelectedMode) or nameof(TargetSize) or nameof(Quality) or nameof(OutputFolder)
                or nameof(TrimStart) or nameof(TrimEnd) or nameof(Resolution) or nameof(FrameRate) or nameof(Preset) or nameof(SelectedEncoder)
                or nameof(Autopilot) or nameof(AllowDropSubtitles) or nameof(ToneMapHdr) or nameof(PreserveHdr10) or nameof(IsBusy) or nameof(HasTargetSizeError) or nameof(AudioTrack) or nameof(MuteAudio) or nameof(AudioSelection) or nameof(AudioBitrateKbps) or nameof(AudioChannels) or nameof(AudioLanguages) or nameof(AudioPrimaryLanguage) or nameof(PrimaryAudioTrack)) { RefreshFlow(); RefreshCleanInspector(); }
        };
        RefreshFlow();
    }
    private void FlowItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QueueItem.ResultPath) or nameof(QueueItem.ResultOptions) or nameof(QueueItem.ResultBytes)
            or nameof(QueueItem.Status) or nameof(QueueItem.ProfileLabel)) RefreshFlow();
    }
    public EncodeOptions GetFileOptions(QueueItem? item) => item?.Profile is { } own ? own with { OutputFolder = OutputFolder, Sample = false } : Options(false);
    public FileOptionsEditor CreateEditor(QueueItem? item) => new(this, item, GetFileOptions(item));
    public void CommitOptions(QueueItem? item, EncodeOptions options)
    {
        if (released || IsBusy) throw new InvalidOperationException("Дождитесь завершения обработки.");
        if (item != null) {
            if (!Files.Contains(item)) throw new InvalidOperationException("Файл уже убран из очереди.");
            item.Profile = options; item.RefreshProfile(); SelectedFile = item;
        } else {
            SelectedFormat = options.Format; SelectedMode = options.TargetMegabytes == null ? 0 : 1;
            Quality = options.Quality; TargetSize = (options.TargetMegabytes ?? 100).ToString(System.Globalization.CultureInfo.InvariantCulture);
            TrimStart = EncodeRules.Number(options.Start); TrimEnd = options.End is double end ? EncodeRules.Number(end) : "";
            SelectedEncoder = Encoders.FirstOrDefault(e => e.Id == options.Encoder) ?? Encoders[0];
            Resolution = options.Resolution; FrameRate = options.FrameRate; Preset = options.Preset; Autopilot = options.Autopilot; AllowDropSubtitles = options.DropSubtitles; ToneMapHdr = options.ToneMapHdr ?? true; PreserveHdr10 = options.PreserveHdr10;
            AudioTrack = options.AudioTrack; MuteAudio = options.MuteAudio; AudioSelection = options.AudioSelection; AudioBitrateKbps = options.AudioBitrateKbps; AudioChannels = options.AudioChannels; AudioLanguages = options.AudioLanguages; AudioPrimaryLanguage = options.AudioPrimaryLanguage; PrimaryAudioTrack = options.PrimaryAudioTrack;
        }
        OnPropertyChanged(nameof(SelectedProfileNotice)); RefreshSizes(); RefreshFlow(); SaveQueue(); RefreshCleanInspector();
    }
    public void ResetFileOptions(QueueItem item)
    {
        if (released || IsBusy || !Files.Contains(item)) return;
        item.Profile = null; item.RefreshProfile(); RefreshSizes(); RefreshFlow(); SaveQueue(); RefreshCleanInspector();
    }
    public void ApplyDefaultsToAll()
    {
        if (released || IsBusy) return;
        foreach (var item in Files) { item.Profile = null; item.RefreshProfile(); }
        RefreshSizes(); RefreshFlow(); SaveQueue(); RefreshCleanInspector(); Status = "Общие параметры применены ко всей очереди.";
    }
    public async Task SampleFileAsync(QueueItem item, EncodeOptions options)
    {
        if (released || IsBusy || !Files.Contains(item)) return;
        SelectedFile = item;
        var previousSample = item.SamplePath;
        await RunAsync([item], options with { Sample = true }, useFileProfiles: false);
        if (item.SamplePath != previousSample && File.Exists(item.SamplePath)) { OpenPreview(item); Preview.SelectSampleCommand.Execute(null); }
    }
    public async Task LoadQueueThumbnailAsync(QueueItem item)
    {
        if (released || item.ThumbnailRequested || item.Media.IsAudioOnly) return;
        item.ThumbnailRequested = true; string? path = null; var entered = false;
        try {
            await thumbnailGate.WaitAsync(lifetime.Token); entered = true;
            if (released || !Files.Contains(item)) return;
            path = await engine.ThumbnailAsync(item.Media, Path.Combine(dataFolder, "thumbnails"), lifetime.Token);
            if (path != null && !released && Files.Contains(item)) { using var input = File.OpenRead(path); item.QueueThumbnail = Bitmap.DecodeToWidth(input, 160); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException or ArgumentException) { }
        finally { if (entered) thumbnailGate.Release(); if (path != null) { try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } }
    }
    private void RefreshFlow()
    {
        long total = 0, source = 0; var unknown = false;
        EncodeOptions? defaults = null; try { defaults = Options(false); } catch (ArgumentException) { }
        foreach (var item in Files) {
            item.CanEdit = IsIdle;
            source += item.Media.Bytes;
            var options = item.Profile is { } own ? own with { OutputFolder = OutputFolder, Sample = false } : defaults;
            var format = options?.Format ?? Math.Clamp(SelectedFormat, 0, Formats.Length - 1);
            item.RowFormat = Formats[format];
            long? size = null;
            if (options != null && EncodeRules.SameResultOptions(item.ResultOptions, options, item.Media) && File.Exists(item.ResultPath)) { size = item.ResultBytes; item.RowResult = size is long bytes ? MediaInfo.FormatBytes(bytes) : "Готово"; }
            else if (format == 1) { size = item.Media.Bytes; item.RowResult = "≈ " + item.Media.Size; }
            else if (UnifiedMediaEngine.IsAudioFormat(format)) item.RowResult = "После экспорта";
            else if (options?.TargetMegabytes is int mb) { size = mb * 1_000_000L; item.RowResult = "≈ " + MediaInfo.FormatBytes(size.Value); }
            else item.RowResult = options == null ? "Проверьте параметры" : "Качество · " + options.Quality;
            var state = item.Status == "Готово" && !File.Exists(item.ResultPath) ? "Результат недоступен · можно повторить"
                : item.Status == "Готово" && !EncodeRules.SameResultOptions(item.ResultOptions, options, item.Media) ? "Параметры изменены · нужен повторный экспорт" : item.Status;
            var hdrNote = item.Media.IsHdr && options != null && !UnifiedMediaEngine.IsAudioFormat(format)
                ? (format == 1 ? " · HDR без изменений" : options.PreserveHdr10 ? " · HDR10 · 10-bit CPU" : options.ToneMapHdr == true && !item.Media.IsDolbyVisionProfile5 ? " · HDR → SDR" : "")
                : "";
            var audioNote = options == null || options.StreamCopy ? "" : !UnifiedMediaEngine.IsAudioFormat(format) && options.MuteAudio ? " · Без звука"
                : options.AudioLanguages != null ? " · Языки: " + options.AudioLanguages
                : options.AudioSelection != null ? " · Аудио №" + string.Join(",", (EncodeRules.ParseAudioSelection(options.AudioSelection) ?? []).Select(track => (long)track + 1))
                : options.AudioTrack is int track ? $" · Аудио №{(long)track + 1}" : "";
            item.RowDetail = state + hdrNote + audioNote + (item.Profile == null ? "" : " · Свой профиль");
            if (size == null) unknown = true; else total += size.Value;
        }
        FlowSummary = !HasQueue ? "Добавьте видео или аудио" : MediaInfo.FormatBytes(source) + (unknown ? " → размер станет известен после экспорта" : " → ≈ " + MediaInfo.FormatBytes(total));
        foreach (var name in new[] { nameof(HasQueue), nameof(FlowCount), nameof(FlowAction), nameof(IsConversionTask), nameof(FlowScope), nameof(FlowSummary), nameof(FlowCanStart), nameof(HasFlowValidationError), nameof(FlowValidationError), nameof(OutputFolderDisplay), nameof(CanEstimateSpeed), nameof(ShowCompressionHint), nameof(CompressionHint), nameof(HasSubtitleWarning), nameof(ShowSubtitleActions), nameof(InspectorBlockReason), nameof(HasInspectorBlockReason), nameof(InspectorResultDescription), nameof(HasInspectorResult), nameof(WorkspaceEncoderLabel), nameof(HasWorkspaceStatus), nameof(ShowWideAddBar) }) OnPropertyChanged(name);
    }
}




