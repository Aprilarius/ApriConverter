using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Threading;

namespace Apriconverter.Desktop;

public sealed record EncoderChoice(string Id, string Label)
{
    public override string ToString() => Label;
}

public partial class MainViewModel : ObservableObject
{
    private readonly MediaEngine engine = new(Path.Combine(AppContext.BaseDirectory, "tools"));
    private readonly string dataFolder = ResolveDefaultDataFolder();
    private readonly ProcessingContext processing;
    private readonly UnifiedMediaEngine unified;
    private readonly QueueStore queueStore;
    private readonly DispatcherTimer snapshotTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool snapshotDirty;
    private bool appearanceDirty;
    private bool appearanceInitialized;
    private bool released;
    private readonly CancellationTokenSource lifetime = new();
    private string? restoredEncoderId;
    [ObservableProperty] private bool glassEnabled = DefaultGlassEnabled();
    [ObservableProperty] private double glassIntensity;
    public double WindowOpacity => !double.IsFinite(GlassIntensity) || GlassIntensity <= 0 ? 1.0 : Math.Clamp(1.0 - (GlassIntensity / 100.0) * 0.25, 0.75, 1.0);
    public string TransparencyDisplay => !double.IsFinite(GlassIntensity) || GlassIntensity <= 0 ? "0% (непрозрачно)" : $"{(int)Math.Round(Math.Clamp(GlassIntensity, 0, 100))}%";
    partial void OnGlassIntensityChanged(double value)
    {
        OnPropertyChanged(nameof(WindowOpacity)); OnPropertyChanged(nameof(WindowOpacityLabel));
        OnPropertyChanged(nameof(TransparencyDisplay));
        if (appearanceInitialized) appearanceDirty = true;
    }
    partial void OnGlassEnabledChanged(bool value) { if (appearanceInitialized) appearanceDirty = true; }
    public bool IsCompressionWorkspace => IsTranscoding && IsVideoOutput && SelectedMode == 1;
    public bool IsVideoWorkspace => IsVideoOutput && !IsCompressionWorkspace;
    public bool IsAudioWorkspace => !IsVideoOutput;
    [RelayCommand] private void SelectVideo() { if (IsBusy) return; SelectedFormat = 0; SelectedMode = 0; }
    [RelayCommand] private void SelectCompression() { if (IsBusy) return; SelectedFormat = 0; SelectedMode = 1; }
    [RelayCommand] private void SelectAudio() { if (IsBusy) return; SelectedFormat = 7; }
    private void RefreshWorkspace() { RefreshEncoderAvailability(); OnPropertyChanged(nameof(IsCompressionWorkspace)); OnPropertyChanged(nameof(IsVideoWorkspace)); OnPropertyChanged(nameof(IsAudioWorkspace)); }
    private static bool DefaultGlassEnabled()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) is not int value || value != 0; }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return true; }
    }
    private sealed record AppearanceSettings(bool GlassEnabled, double GlassIntensity, string Theme = "Тёмная");
    private void LoadAppearance()
    {
        try {
            var path = Path.Combine(dataFolder, "appearance.json");
            if (File.Exists(path)) {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (JsonSerializer.Deserialize<AppearanceSettings>(stream) is { } settings) {
                    GlassEnabled = settings.GlassEnabled; GlassIntensity = double.IsFinite(settings.GlassIntensity) ? Math.Clamp(settings.GlassIntensity, 0, 100) : 0;
                    ThemeChoice = ThemeChoices.Contains(settings.Theme) ? settings.Theme : "Тёмная";
                }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        finally { appearanceInitialized = true; }
    }
    internal void FlushAppearance() { if (appearanceDirty) { appearanceDirty = false; SaveAppearance(); } }
    private void SaveAppearance()
    {
        string? temporary = null;
        try {
            Directory.CreateDirectory(dataFolder); temporary = Path.Combine(dataFolder, $"appearance.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temporary, JsonSerializer.Serialize(new AppearanceSettings(GlassEnabled, Math.Clamp(double.IsFinite(GlassIntensity) ? GlassIntensity : 0, 0, 100), ThemeChoice)));
            var target = Path.Combine(dataFolder, "appearance.json");
            for (var attempt = 0; attempt < 5; attempt++) {
                try { File.Move(temporary, target, true); break; }
                catch (IOException) when (attempt < 4) { Thread.Sleep(30); }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Debug.WriteLine(e.Message); }
        finally { if (temporary != null) { try { File.Delete(temporary); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } }
    }
    private CancellationTokenSource? conversion;
    private bool targetInitialized;
    private CancellationTokenSource? thumbnailRequest;
    private readonly SemaphoreSlim thumbnailGate = new(1, 1);
    public PreviewViewModel Preview { get; }
    public ObservableCollection<QueueItem> Files { get; } = [];
    public ObservableCollection<EncoderChoice> Encoders { get; } = [new("libx264", "CPU · совместимый режим")];
    public string[] Formats { get; } = UnifiedMediaEngine.Formats;
    public string[] Resolutions { get; } = ["Same as source", "3840 × 2160", "1920 × 1080", "1280 × 720"];
    public string[] FrameRates { get; } = ["Same as source", "60 fps", "30 fps", "24 fps"];
    public string[] Presets { get; } = ["Balanced", "Best quality", "Maximum speed", "Turbo"];
    [ObservableProperty] private string resolution = "Same as source";
    [ObservableProperty] private string frameRate = "Same as source";
    [ObservableProperty] private string preset = "Balanced";
    [ObservableProperty] private decimal parallelJobs = 1;
    [ObservableProperty] private bool autopilot;
    [ObservableProperty] private bool isPaused;
    [ObservableProperty] private bool isProcessing;
    public string PauseLabel => IsPaused ? "Продолжить" : "Пауза";
    partial void OnIsPausedChanged(bool value) => OnPropertyChanged(nameof(PauseLabel));
    [RelayCommand] private void PauseResume() { if (!IsProcessing) return; IsPaused = !IsPaused; if (IsPaused) unified.Pause(); else unified.Resume(); }
    [ObservableProperty] private string downloadUrl = "";
    [ObservableProperty] private string downloadQuality = "Best";
    public string[] DownloadQualities { get; } = ["Best", "1080p", "720p", "480p", "Audio · MP3", "Audio · FLAC"];
    public bool DownloaderAvailable => processing.Downloader.IsAvailable;
    public string SelectedProfileNotice => SelectedFile?.Profile is { } profile ? $"Свой профиль: {Formats[Math.Clamp(profile.Format, 0, Formats.Length - 1)]} · {(profile.TargetMegabytes is int mb ? mb + " МБ" : "качество " + profile.Quality)}" : "Применяются к файлам без своего профиля.";
    public string[] Modes { get; } = ["Качество", "Целевой размер"];
    [ObservableProperty] private QueueItem? selectedFile;
    [ObservableProperty] private Bitmap? thumbnail;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string status = "Добавьте видео, чтобы начать. Исходники останутся на месте.";
    [ObservableProperty] private string hardwareStatus = "Проверяем медиадвижок…";
    [ObservableProperty] private int selectedFormat;
    [ObservableProperty] private int selectedMode;
    [ObservableProperty] private EncoderChoice? selectedEncoder;
    [ObservableProperty] private double quality = 23;
    [ObservableProperty] private string targetSize = "100";
    [ObservableProperty] private string trimStart = "0";
    [ObservableProperty] private string trimEnd = "";
    [ObservableProperty] private bool allowDropSubtitles;
    [ObservableProperty] private bool toneMapHdr = true;
    [ObservableProperty] private bool preserveHdr10;
    [ObservableProperty] private int? audioTrack;
    [ObservableProperty] private bool muteAudio;
    [ObservableProperty] private string? audioSelection;
    [ObservableProperty] private string? audioLanguages;
    [ObservableProperty] private string? audioPrimaryLanguage;
    [ObservableProperty] private int? primaryAudioTrack;
    [ObservableProperty] private int? audioBitrateKbps;
    [ObservableProperty] private int? audioChannels;
    [ObservableProperty] private double overallProgress;
    [ObservableProperty] private string queueSummary = "";
    [ObservableProperty] private string outputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "apriconverter");
    [ObservableProperty] private string selectedTab = "Рабочая область";
    public bool IsIdle => !IsBusy;
    public bool HasFile => SelectedFile != null;
    public bool HasThumbnail => Thumbnail != null;
    public bool IsQualityMode => (SelectedMode == 0 || UnifiedMediaEngine.IsAnimatedFormat(SelectedFormat)) && IsVideoOutput;
    public bool IsSizeMode => SelectedMode == 1 && IsVideoOutput && !UnifiedMediaEngine.IsAnimatedFormat(SelectedFormat);
    public bool IsTranscoding => SelectedFormat != 1;
    public bool IsVideoOutput => !UnifiedMediaEngine.IsAudioFormat(SelectedFormat);
    public string FileTitle => SelectedFile?.Name ?? "Ваше видео. Новый формат.";
    public string FileDetails => SelectedFile?.Media.Summary.Replace(" fps", " кадр/с") ?? "Локальная обработка · без загрузки в облако";
    public string SourceSize => SelectedFile?.Media.Size ?? "—";
    public string SourceFormat => SelectedFile?.Media.VideoCodec.ToUpperInvariant() ?? "Исходник";
    public string SourceDuration => SelectedFile?.Media.Length ?? "00:00";
    public string TrackDetails => SelectedFile is { } file ? $"Аудиодорожек: {file.Media.AudioTracks} · Субтитров: {file.Media.SubtitleTracks} · {file.Media.HdrLabel}" : "Информация появится после анализа";
    public string ResultTitle => Formats[Math.Clamp(SelectedFormat, 0, Formats.Length - 1)];
    public string ResultDetails => SelectedFormat == 1 ? "Копирование всех дорожек и вложений" : !IsVideoOutput ? AudioTrack is int audio ? $"Извлечение аудиодорожки №{(long)audio + 1}" : "Извлечение первой аудиодорожки"
        : AudioLanguages != null ? "Языки: " + AudioLanguages
        : MuteAudio ? "Видео без звука" : AudioSelection != null ? "Аудиодорожки №" + string.Join(", ", (EncodeRules.ParseAudioSelection(AudioSelection) ?? []).Select(track => (long)track + 1)) + $" · {AudioBitrateKbps ?? 192} кбит/с на дорожку"
        : AudioTrack is int track ? $"Аудиодорожка №{(long)track + 1} · {AudioBitrateKbps ?? 192} кбит/с"
        : SelectedMode == 1 && SelectedFormat == 0 ? (IsGpuEncoderSelected ? "GPU · однопроходный VBR · AAC 192 кбит/с на дорожку" : "Два прохода на CPU · AAC 192 кбит/с на дорожку") : "CPU/GPU · все аудиодорожки → AAC";
    private EncodeOptions DefaultAudioOptions => new(OutputFolder, Format: SelectedFormat, StreamCopy: SelectedFormat == 1, AudioTrack: AudioTrack, MuteAudio: MuteAudio, AudioSelection: AudioSelection, AudioBitrateKbps: AudioBitrateKbps, AudioChannels: AudioChannels, AudioLanguages: AudioLanguages, AudioPrimaryLanguage: AudioPrimaryLanguage, PrimaryAudioTrack: PrimaryAudioTrack);
    public string TargetHint => !EncodeRules.UsesExtendedPipeline(SelectedFormat, Resolution, FrameRate, Preset, Autopilot)
        ? (IsGpuEncoderSelected
            ? "GPU · однопроходный VBR. Размер приблизительный; точность ниже, чем у двух проходов CPU."
            : "Два прохода на CPU. Допуск размера — до +5%.")
        : "Однопроходное управление битрейтом. Цель приблизительная; итоговый размер появится после экспорта.";
    public string QueueCount => $"{Files.Count} в подборке";
    public string QualityLabel => $"{Quality:0} · {(Quality < 21 ? "выше качество" : Quality > 26 ? "компактнее" : "баланс")}";
    public string MainAction => SelectedMode == 1 && SelectedFormat == 0 ? "Сжать подборку" : "Запустить подборку";
    public int MinimumTargetMb { get { try { return SelectedFile is { } file && TryDuration(out var duration)
        ? EncodeRules.MinimumTargetMegabytes(duration, EncodeRules.OutputAudioTracks(file.Media, DefaultAudioOptions), EncodeRules.AudioBitrate(DefaultAudioOptions)) : 1; } catch (ArgumentException) { return 1; } } }
    public double MaximumTargetMb => Math.Max(MinimumTargetMb * 2d, Math.Max(SelectedFile?.Media.Bytes / 1_000_000d ?? 200,
        int.TryParse(TargetSize, out var target) && target > 0 ? target : 0));
    public double TargetSliderValue
    {
        get => int.TryParse(TargetSize, out var value) ? Math.Clamp(value, MinimumTargetMb, MaximumTargetMb) : MinimumTargetMb;
        set { if (double.IsFinite(value)) TargetSize = Math.Clamp((int)Math.Round(value), MinimumTargetMb, (int)Math.Ceiling(MaximumTargetMb)).ToString(CultureInfo.InvariantCulture); }
    }
    public string TargetMinimumLabel => $"От {MinimumTargetMb} МБ";
    public string TargetMaximumLabel => MediaInfo.FormatBytes((long)(MaximumTargetMb * 1_000_000));
    public string TargetSizeDisplay => int.TryParse(TargetSize, out var value) && value > 0 ? MediaInfo.FormatBytes(value * 1_000_000L) : "—";
    public string TargetSizeError
    {
        get
        {
            if (!IsSizeMode || !IsTranscoding || !IsVideoOutput || !HasFile) return "";
            if (!int.TryParse(TargetSize, out var size) || size <= 0) return "Введите размер целым числом мегабайт.";
            if (!TryDuration(out var duration)) return "Проверьте начало и конец обрезки.";
            try { EncodeRules.TargetVideoBitrate(size, duration, EncodeRules.OutputAudioTracks(SelectedFile!.Media, DefaultAudioOptions), EncodeRules.AudioBitrate(DefaultAudioOptions)); return ""; }
            catch (ArgumentException) { return $"Для этого диапазона нужно не менее {MinimumTargetMb} МБ. Увеличьте размер или сократите видео."; }
        }
    }
    public bool HasTargetSizeError => TargetSizeError.Length > 0;
    public bool CanConvert => HasFile && !HasTargetSizeError;
    public string SizeScope => Files.Count > 1 ? "Целевой размер на каждый файл подборки" : "Целевой размер файла";
    private long? ActualResultBytes
    {
        get { try { return SelectedFile is { } item && File.Exists(item.ResultPath) && EncodeRules.SameResultOptions(item.ResultOptions, EffectiveOptions(item, Options(false)), item.Media) ? item.ResultBytes : null; } catch (ArgumentException) { return null; } }
    }
    private bool DisplayCopy => SelectedFile?.Profile is { } profile ? profile.StreamCopy : !IsTranscoding;
    private bool DisplayAudio => SelectedFile?.Profile is { } profile ? UnifiedMediaEngine.IsAudioFormat(profile.Format) : !IsVideoOutput;
    private int? DisplayTarget => SelectedFile?.Profile is { } profile ? profile.TargetMegabytes : IsSizeMode && int.TryParse(TargetSize, out var value) && value > 0 ? value : null;
    public string ResultSizeCaption => ActualResultBytes != null ? "Фактический размер" : DisplayCopy ? "Размер после перепаковки" : DisplayTarget != null ? "Ожидаемый размер · цель" : "Размер после конвертации";
    public string ResultSizeDisplay => ActualResultBytes is long bytes ? MediaInfo.FormatBytes(bytes)
        : !HasFile ? "—" : DisplayCopy ? "≈ " + SourceSize : DisplayAudio ? "После экспорта" : DisplayTarget is int mb ? "≈ " + MediaInfo.FormatBytes(mb * 1_000_000L) : "Зависит от качества";
    public string SizeDifference
    {
        get
        {
            var original = SelectedFile?.Media.Bytes ?? 0;
            if (DisplayAudio && ActualResultBytes == null) return "Первая аудиодорожка · без видео";
            long? destination = ActualResultBytes;
            if (destination == null && !DisplayCopy && !DisplayAudio && DisplayTarget is int mb) destination = mb * 1_000_000L;
            if (original <= 0 || destination == null) return IsTranscoding && HasFile ? "Задайте размер или оцените результат пробой" : "";
            var difference = 100d * (original - destination.Value) / original;
            return difference >= 0 ? $"Меньше на {difference:0.#}% · экономия {MediaInfo.FormatBytes(original - destination.Value)}"
                : $"Больше исходника на {-difference:0.#}%";
        }
    }
    public bool CanChooseTarget => HasFile && SelectedFile?.Profile == null && IsTranscoding && IsVideoOutput && IsQualityMode && IsIdle;

    private bool TryDuration(out double duration)
    {
        duration = 0;
        if (SelectedFile == null || !double.TryParse(TrimStart.Replace(',', '.'), CultureInfo.InvariantCulture, out var start) || !double.IsFinite(start)) return false;
        double? end = null;
        if (!string.IsNullOrWhiteSpace(TrimEnd))
        {
            if (!double.TryParse(TrimEnd.Replace(',', '.'), CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed)) return false;
            end = parsed;
        }
        try { duration = EncodeRules.Duration(SelectedFile.Media, new EncodeOptions(OutputFolder, Start: start, End: end)); return true; }
        catch (ArgumentException) { return false; }
    }
    private void RefreshSizes()
    {
        foreach (var name in new[] { nameof(MinimumTargetMb), nameof(MaximumTargetMb), nameof(TargetSliderValue), nameof(TargetMinimumLabel), nameof(TargetMaximumLabel),
            nameof(TargetSizeDisplay), nameof(TargetSizeError), nameof(HasTargetSizeError), nameof(CanConvert), nameof(SizeScope), nameof(ResultSizeCaption), nameof(ResultSizeDisplay), nameof(SizeDifference), nameof(CanChooseTarget) })
            OnPropertyChanged(name);
    }
    [RelayCommand] private void ChooseTarget() => SelectedMode = 1;

    public MainViewModel(string? toolsDirectory = null, string? stateDirectory = null)
    {
        if (toolsDirectory != null) engine = new(toolsDirectory);
        if (stateDirectory != null) dataFolder = Path.GetFullPath(stateDirectory);
        processing = new(Path.GetDirectoryName(engine.Ffmpeg)!, dataFolder, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ApriConverter", "Downloads"));
        unified = new(processing);
        queueStore = new(Path.Combine(dataFolder, "queue.json"));
        Preview = new PreviewViewModel(engine);
        SelectedEncoder = Encoders[0];
        Files.CollectionChanged += (_, _) => { snapshotDirty = true; OnPropertyChanged(nameof(QueueCount)); RefreshSizes(); };
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(OutputFolder) or nameof(SelectedFormat) or nameof(SelectedMode) or nameof(Quality) or nameof(TargetSize) or nameof(TrimStart) or nameof(TrimEnd) or nameof(AllowDropSubtitles) or nameof(ToneMapHdr) or nameof(PreserveHdr10) or nameof(SelectedEncoder) or nameof(Resolution) or nameof(FrameRate) or nameof(Preset) or nameof(ParallelJobs) or nameof(Autopilot) or nameof(AudioTrack) or nameof(MuteAudio) or nameof(AudioSelection) or nameof(AudioBitrateKbps) or nameof(AudioChannels) or nameof(AudioLanguages) or nameof(AudioPrimaryLanguage) or nameof(PrimaryAudioTrack)) snapshotDirty = true; };
        snapshotTimer.Tick += (_, _) => {
            if (appearanceDirty) { appearanceDirty = false; SaveAppearance(); }
            if (snapshotDirty) { snapshotDirty = false; SaveQueue(); }
        };
        LoadAppearance();
        InitializeFlow();
        InitializePerformance();
        InitializePresets();
        InitializeQueueActions();
        InitializeExtensions();
    }

    public async Task InitializeAsync(string[] args)
    {
        if (released) return;
        try
        {
            Directory.CreateDirectory(dataFolder);
            if (!engine.IsAvailable) { HardwareStatus = "Медиадвижок не найден"; Status = "Поместите ffmpeg.exe и ffprobe.exe в папку tools рядом с приложением."; return; }
            HardwareStatus = "CPU готов · проверяем GPU";
            await RestoreQueueAsync(queueStore.Load());
            if (released) return;
            snapshotTimer.Start();
            var importPaths = LaunchArguments.Paths(args, Environment.CurrentDirectory);
            if (importPaths.Length > 0) await ImportAsync(MainWindow.ExpandMediaPaths(importPaths));
            IsCheckingHardware = true;
            var available = await engine.DetectEncodersAsync(lifetime.Token);
            if (released) return;
            foreach (var encoder in available.Where(e => e != "libx264"))
                Encoders.Add(new(encoder, encoder switch { "h264_amf" => "AMD · аппаратный H.264", "h264_nvenc" => "NVIDIA · аппаратный H.264", _ => "Intel · аппаратный H.264" }));
            if (!Encoders.Any(e => e.Id == "auto")) Encoders.Add(new("auto", "Авто · проверенный GPU или CPU"));
            var preferred = preferredEncoderId ?? restoredEncoderId;
            if (preferred != null) SelectedEncoder = Encoders.FirstOrDefault(encoder => encoder.Id == preferred) ?? Encoders[0];
            else if (available.Count > 1) SelectedEncoder = Encoders.FirstOrDefault(encoder => encoder.Id == "auto") ?? Encoders[0];
            RefreshEncoderAvailability();
            RefreshCleanInspector();
            HardwareStatus = available.Count > 1 ? "CPU и GPU H.264 проверены коротким экспортом" : "CPU готов · GPU H.264 не прошёл проверку";
            if (preferred != null && !Encoders.Any(e => e.Id == preferred)) HardwareStatus += " · Сохранённый кодировщик недоступен, выбран CPU";
            IsCheckingHardware = false;
            var caps = await engine.DetectCodecCapabilitiesAsync(available, lifetime.Token);
            if (!released) {
                var supported = caps.Where(kv => kv.Value).Select(kv => kv.Key).ToArray();
                GpuCodecSummary = supported.Length > 0 ? $"Кодеки GPU: {string.Join(", ", supported)}" : "";
            }
        }
        catch (OperationCanceledException) when (released) { }
        catch (Exception error) { if (!released) { Status = Friendly(error); HardwareStatus = "Проверка движка не завершена"; } }
        finally { IsCheckingHardware = false; }
    }

    public async Task ImportAsync(IEnumerable<string> paths)
    {
        if (released || IsBusy) return;
        CancelPostQueueAction();
        IsBusy = true;
        conversion = new CancellationTokenSource();
        var token = conversion.Token;
        var failures = new List<string>();
        try
        {
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                try {
                    var fullPath = Path.GetFullPath(path);
                    if (Files.Any(f => string.Equals(f.Media.Path, fullPath, StringComparison.OrdinalIgnoreCase))) continue;
                    var media = await engine.ProbeAsync(fullPath, token); var item = new QueueItem(media); Files.Add(item); SelectedFile = item; if (media.IsAudioOnly) SelectedFormat = 7;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception error) {
                    var label = string.IsNullOrWhiteSpace(path) ? "(пустой путь)" : Path.GetFileName(path);
                    failures.Add((string.IsNullOrEmpty(label) ? path : label) + ": " + Friendly(error));
                }
            }
            OnPropertyChanged(nameof(QueueCount));
            Status = failures.Count > 0 ? string.Join("\n", failures) : $"Добавлено файлов: {Files.Count}. Выберите результат и запустите подборку.";
        }
        catch (OperationCanceledException) { Status = "Импорт отменён. Уже добавленные файлы сохранены в подборке."; }
        finally { conversion.Dispose(); conversion = null; IsBusy = false; SaveQueue(); }
    }

    partial void OnSelectedFileChanged(QueueItem? value)
    {
        if (!AcceptInspectorSelection(value)) return;
        LosslessPreviewLabel = "";
        RefreshQueueActions();
        Preview.SetFiles(value?.Media, value?.ResultPath, value?.SamplePath);
        OnPropertyChanged(nameof(SelectedProfileNotice));
        if (value != null && !targetInitialized) TargetSize = Math.Max(MinimumTargetMb, (int)Math.Ceiling(value.Media.Bytes * .6 / 1_000_000)).ToString(CultureInfo.InvariantCulture);
        foreach (var name in new[] { nameof(HasFile), nameof(FileTitle), nameof(FileDetails), nameof(SourceSize), nameof(SourceFormat), nameof(SourceDuration), nameof(TrackDetails) }) OnPropertyChanged(name);
        _ = LoadThumbnailAsync(value);
        RefreshSizes();
    }
    private async Task LoadThumbnailAsync(QueueItem? item)
    {
        thumbnailRequest?.Cancel();
        using var request = new CancellationTokenSource();
        thumbnailRequest = request;
        Thumbnail = null;
        string? file = null; var entered = false;
        try {
            if (item == null) return;
            await thumbnailGate.WaitAsync(request.Token); entered = true;
            file = await engine.ThumbnailAsync(item.Media, Path.Combine(dataFolder, "thumbnails"), request.Token);
            if (file != null && !request.IsCancellationRequested && SelectedFile == item) {
                using var stream = File.OpenRead(file);
                var decoded = new Bitmap(stream);
                Thumbnail = decoded;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException) { }
        finally {
            if (file != null) { try { File.Delete(file); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } }
            if (entered) thumbnailGate.Release();
            if (ReferenceEquals(thumbnailRequest, request)) thumbnailRequest = null;
        }
    }
    public void ReleaseResources() { if (released) return; DisposeInspector(); released = true; ReleaseExtensions(); lifetime.Cancel(); conversion?.Cancel(); unified.Resume(); snapshotTimer.Stop(); FlushAppearance(); SaveQueue(); thumbnailRequest?.Cancel(); Thumbnail = null; foreach (var item in Files) { item.QueueThumbnail = null; } _ = Preview.DisposeAsync().AsTask(); processing.Downloader.CancelAll(); }
    partial void OnIsBusyChanged(bool value) { if (value) { WorkspaceSection = 0; IsPreviewOpen = false; Preview.PauseForProcessing(); } OnPropertyChanged(nameof(IsIdle)); OnPropertyChanged(nameof(CanDownload)); OnPropertyChanged(nameof(CanLosslessCut)); RefreshSizes(); }
    partial void OnThumbnailChanged(Bitmap? oldValue, Bitmap? newValue) { if (!ReferenceEquals(oldValue, newValue)) oldValue?.Dispose(); OnPropertyChanged(nameof(HasThumbnail)); }
    partial void OnSelectedModeChanged(int value) { RefreshCleanInspector(); RefreshWorkspace(); OnPropertyChanged(nameof(IsQualityMode)); OnPropertyChanged(nameof(IsSizeMode)); OnPropertyChanged(nameof(ResultDetails)); OnPropertyChanged(nameof(MainAction)); RefreshSizes(); }
    partial void OnSelectedFormatChanged(int value) { RefreshCleanInspector(); RefreshWorkspace(); OnPropertyChanged(nameof(IsVideoOutput)); OnPropertyChanged(nameof(IsTranscoding)); OnPropertyChanged(nameof(IsQualityMode)); OnPropertyChanged(nameof(IsSizeMode)); OnPropertyChanged(nameof(ResultTitle)); OnPropertyChanged(nameof(ResultDetails)); OnPropertyChanged(nameof(MainAction)); OnPropertyChanged(nameof(TargetHint)); RefreshEncoderAvailability(); RefreshSizes(); }
    partial void OnResolutionChanged(string value) { OnPropertyChanged(nameof(TargetHint)); RefreshEncoderAvailability(); }
    partial void OnFrameRateChanged(string value) { OnPropertyChanged(nameof(TargetHint)); RefreshEncoderAvailability(); }
    partial void OnPresetChanged(string value) { OnPropertyChanged(nameof(TargetHint)); RefreshEncoderAvailability(); }
    partial void OnAutopilotChanged(bool value) { OnPropertyChanged(nameof(TargetHint)); RefreshEncoderAvailability(); }
    partial void OnTargetSizeChanged(string value) { targetInitialized = true; RefreshSizes(); }
    partial void OnTrimStartChanged(string value) => RefreshSizes();
    partial void OnTrimEndChanged(string value) => RefreshSizes();
    partial void OnQualityChanged(double value) { OnPropertyChanged(nameof(QualityLabel)); RefreshSizes(); }
    partial void OnSelectedEncoderChanged(EncoderChoice? value) { RefreshEncoderAvailability(); OnPropertyChanged(nameof(ResultDetails)); OnPropertyChanged(nameof(TargetHint)); OnPropertyChanged(nameof(CompressionHint)); OnPropertyChanged(nameof(WorkspaceEncoderLabel)); RefreshSizes(); }
    partial void OnOutputFolderChanged(string value) => RefreshSizes();
    partial void OnAllowDropSubtitlesChanged(bool value) => RefreshSizes();
    partial void OnToneMapHdrChanged(bool value) => RefreshSizes();
    partial void OnPreserveHdr10Changed(bool value) => RefreshSizes();
    partial void OnAudioLanguagesChanged(string? value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }
    partial void OnAudioPrimaryLanguageChanged(string? value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }
    partial void OnPrimaryAudioTrackChanged(int? value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }
    partial void OnAudioTrackChanged(int? value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }
    partial void OnMuteAudioChanged(bool value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }
    partial void OnAudioSelectionChanged(string? value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }
    partial void OnAudioBitrateKbpsChanged(int? value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }
    partial void OnAudioChannelsChanged(int? value) { OnPropertyChanged(nameof(ResultDetails)); RefreshSizes(); }

    private EncodeOptions Options(bool sample)
    {
        double Parse(string value, string label) => double.TryParse(value.Replace(',', '.'), CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : throw new ArgumentException(label + ": введите секунды числом.");
        int? size = null;
        if (SelectedMode == 1 && IsTranscoding && IsVideoOutput)
        {
            if (!int.TryParse(TargetSize, out var parsed) || parsed <= 0) throw new ArgumentException("Укажите целевой размер в мегабайтах.");
            size = parsed;
        }
        return new EncodeOptions(OutputFolder, SelectedEncoder?.Id ?? "libx264", (int)Quality, size,
            SelectedFormat == 1 ? 0 : Parse(TrimStart, "Начало"), SelectedFormat == 1 || string.IsNullOrWhiteSpace(TrimEnd) ? null : Parse(TrimEnd, "Конец"),
            SelectedFormat == 1, AllowDropSubtitles, sample, SelectedFormat, Resolution, FrameRate, Preset, Autopilot, PreserveHdr10 ? false : ToneMapHdr, AudioTrack, MuteAudio, AudioSelection, AudioBitrateKbps, AudioChannels, PreserveHdr10, AudioLanguages, AudioPrimaryLanguage, PrimaryAudioTrack);
    }

    [RelayCommand]
    private async Task ConvertAsync()
    {
        if (HasInspectorChanges) { Status = InspectorBlockReason; return; }
        if (released || IsBusy || Files.Count == 0) return;
        EncodeOptions options;
        QueueItem[] pending;
        try
        {
            options = Options(false);
            pending = Files.Where(f => IsPendingExport(f, options)).ToArray();
            var validation = ValidateExportQueue(pending);
            if (validation.Length > 0) { Status = validation; return; }
            foreach (var item in pending)
            {
                var own = EffectiveOptions(item, options);
                EncodeRules.EnsureAudioAllowed(item.Media, own);
                var duration = EncodeRules.Duration(item.Media, own);
                if (own.TargetMegabytes is int size && !own.StreamCopy) EncodeRules.TargetVideoBitrate(size, duration, EncodeRules.OutputAudioTracks(item.Media, own), EncodeRules.AudioBitrate(own));
            }
        }
        catch (Exception error) { Status = Friendly(error); return; }
        await RunAsync(pending, options);
    }
    [RelayCommand]
    private async Task SampleAsync()
    {
        if (released || IsBusy || SelectedFile == null) return;
        try { await RunAsync([SelectedFile], Options(true)); }
        catch (Exception error) { Status = Friendly(error); }
    }
    private async Task RunAsync(QueueItem[] items, EncodeOptions options, bool useFileProfiles = true)
    {
        if (items.Length == 0) { Status = "Все файлы готовы. Добавьте новые либо уберите готовый файл и добавьте его снова."; return; }
        CancelPostQueueAction();
        IsBusy = true; IsProcessing = true; conversion = new CancellationTokenSource(); OverallProgress = 0;
        var token = conversion.Token;
        var errors = 0;
        var completed = 0;
        long totalInputBytes = 0;
        long totalOutputBytes = 0;
        var batchWatch = Stopwatch.StartNew();
        QueueSummary = "";
        var plan = CreateResourcePlan(items.Length, options.Sample);
        ExecutionSummary = $"Одновременно до {plan.ParallelJobs} · потоков кодека на файл {plan.PerJob.Threads} · {plan.PerJob.Priority}";
        OnPropertyChanged(nameof(ExecutionSummary)); ActiveJobs = 0;
        using var slots = new SemaphoreSlim(plan.ParallelJobs);
        var fractions = new Dictionary<QueueItem, double>(items.Select(item => new KeyValuePair<QueueItem, double>(item, 0)));
        SaveQueue();
        try
        {
            await Task.WhenAll(items.Select(async item =>
            {
                await slots.WaitAsync(token);
                ActiveJobs++;
                var own = useFileProfiles ? EffectiveOptions(item, options) : options;
                var previousStatus = item.Status; var previousProgress = item.Progress;
                item.Status = options.Sample ? "Пробный фрагмент" : "Кодирование";
                try
                {
                    var progress = new Progress<EncodeProgress>(p => { item.Progress = p.Percent; fractions[item] = p.Percent; OverallProgress = fractions.Values.Average(); Status = item.Name + " · " + p.Detail; });
                    own = EncodeRules.ResolveAudioOptions(item.Media, own);
                    var result = await unified.EncodeAsync(item.Media, ResolveRuntimeEncoder(own), progress, token, plan.PerJob);
                    if (options.Sample) { item.SamplePath = result; Status = "Проба готова. Выберите «Проба» под видео для просмотра."; }
                    else {
                        item.LastError = null; item.ResultPath = result; item.ResultBytes = new FileInfo(result).Length; item.ResultOptions = own; item.Status = "Готово";
                        Interlocked.Increment(ref completed);
                        Interlocked.Add(ref totalInputBytes, item.Media.Bytes);
                        Interlocked.Add(ref totalOutputBytes, item.ResultBytes ?? 0L);
                        RefreshSizes(); Status = "Готово: " + result;
                    }
                    if (SelectedFile == item) { LosslessPreviewLabel = ""; Preview.SetFiles(item.Media, item.ResultPath, item.SamplePath); }
                }
                catch (OperationCanceledException) { item.Status = "Отменено"; throw; }
                catch (Exception error) { Interlocked.Increment(ref errors); if (!options.Sample) item.LastError = Friendly(error); item.Status = "Ошибка"; Status = item.Name + ": " + Friendly(error); }
                finally { if (options.Sample) { item.Status = previousStatus; item.Progress = previousProgress; } ActiveJobs--; slots.Release(); SaveQueue(); }
            }));
            if (!options.Sample) {
                var elapsed = MediaInfo.FormatDuration(batchWatch.Elapsed.TotalSeconds);
                QueueSummary = errors > 0
                    ? $"Подборка завершена: {completed} из {items.Length} · Ошибок: {errors} · {elapsed}"
                    : $"Подборка завершена: {completed} из {items.Length} · {MediaInfo.FormatBytes(totalInputBytes)} → {MediaInfo.FormatBytes(totalOutputBytes)} · {elapsed}";
                if (errors > 0 || items.Length > 1) Status = QueueSummary;
                if (errors == 0 && completed > 0 && !token.IsCancellationRequested) _ = TriggerPostQueueActionAsync();
            }
        }
        catch (OperationCanceledException) { Status = "Обработка отменена. Исходники сохранены, незавершённый результат убран."; }
        finally { unified.Resume(); IsPaused = false; await SaveHistoryAsync(); SaveQueue(); conversion.Dispose(); conversion = null; IsProcessing = false; IsBusy = false; }
    }
    private static bool IsPendingExport(QueueItem item, EncodeOptions defaults) =>
        item.Status != "Готово" || !File.Exists(item.ResultPath)
        || !EncodeRules.SameResultOptions(item.ResultOptions, EffectiveOptions(item, defaults), item.Media);
    private static EncodeOptions EffectiveOptions(QueueItem item, EncodeOptions defaults) => item.Profile is { } own ? own with { OutputFolder = defaults.OutputFolder, Sample = defaults.Sample, ToneMapHdr = own.PreserveHdr10 ? false : own.ToneMapHdr ?? defaults.ToneMapHdr } : defaults;
    [RelayCommand] private void SaveFileProfile() { if (IsBusy || SelectedFile == null) return; try { SelectedFile.Profile = Options(false); SelectedFile.RefreshProfile(); OnPropertyChanged(nameof(SelectedProfileNotice)); RefreshSizes(); SaveQueue(); Status = "Текущие настройки закреплены за этим файлом."; } catch (Exception e) { Status = Friendly(e); } }
    [RelayCommand] private void ClearFileProfile() { if (IsBusy || SelectedFile == null) return; SelectedFile.Profile = null; SelectedFile.RefreshProfile(); OnPropertyChanged(nameof(SelectedProfileNotice)); RefreshSizes(); SaveQueue(); Status = "Файл использует общие настройки."; }
    [RelayCommand] private async Task ImportNexaQueueAsync()
    {
        if (IsBusy) return;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaConvert", "conversion-queue.json");
        var snapshot = QueueStore.ReadNexa(path, OutputFolder);
        if (snapshot == null) { Status = "Сохранённая очередь NexaConvert не найдена."; return; }
        await RestoreQueueAsync(snapshot, false); SaveQueue(); Status = "Очередь NexaConvert импортирована. Проверьте настройки перед запуском.";
    }
    private async Task RestoreQueueAsync(SavedQueue? snapshot, bool restoreDefaults = true)
    {
        if (snapshot == null) return;
        if (restoreDefaults) {
            var settings = snapshot.Defaults;
            restoredEncoderId = settings.Encoder;
            OutputFolder = settings.OutputFolder; SelectedFormat = Math.Clamp(settings.Format, 0, Formats.Length - 1);
            Quality = settings.Quality; SelectedMode = settings.TargetMegabytes == null ? 0 : 1; TargetSize = (settings.TargetMegabytes ?? 100).ToString(CultureInfo.InvariantCulture);
            TrimStart = EncodeRules.Number(settings.Start); TrimEnd = settings.End is double end ? EncodeRules.Number(end) : "";
            AllowDropSubtitles = settings.DropSubtitles; ToneMapHdr = settings.ToneMapHdr ?? true; PreserveHdr10 = settings.PreserveHdr10; Resolution = settings.Resolution; FrameRate = settings.FrameRate; Preset = settings.Preset; Autopilot = settings.Autopilot;
            AudioTrack = settings.AudioTrack; MuteAudio = settings.MuteAudio; AudioSelection = settings.AudioSelection; AudioBitrateKbps = settings.AudioBitrateKbps; AudioChannels = settings.AudioChannels; AudioLanguages = settings.AudioLanguages; AudioPrimaryLanguage = settings.AudioPrimaryLanguage; PrimaryAudioTrack = settings.PrimaryAudioTrack;
            ParallelJobs = Math.Clamp(snapshot.ParallelJobs, 1, 4);
        }
        foreach (var saved in snapshot.Files.Take(1000)) {
            if (released) return;
            if (!File.Exists(saved.SourcePath) || Files.Any(f => string.Equals(f.Media.Path, saved.SourcePath, StringComparison.OrdinalIgnoreCase))) continue;
            try {
                var media = await engine.ProbeAsync(saved.SourcePath, lifetime.Token);
                if (released) return;
                var item = new QueueItem(media) { Profile = saved.Profile };
                if (saved.ResultPath is { } result && MediaEngine.IsSafeMediaPath(result) && File.Exists(result)) {
                    item.ResultPath = result; item.ResultBytes = new FileInfo(result).Length; item.ResultOptions = saved.ResultOptions; item.Status = "Готово";
                }
                Files.Add(item);
            } catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or OperationCanceledException) { }
        }
        SelectedFile ??= Files.FirstOrDefault();
        if (Files.Count > 0) Status = "Подборка восстановлена. Обработка начнётся только после нажатия кнопки.";
    }
    private void SaveQueue()
    {
        FlushAppearance();
        try { queueStore.Save(new(1, Options(false), Math.Clamp((int)ParallelJobs, 1, 4), Files.Select(f => new SavedQueueItem(f.Media.Path, f.ResultPath, f.ResultOptions, f.Profile)).ToArray())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Status = "Не удалось сохранить очередь: " + e.Message; }
    }
    [RelayCommand] private async Task DownloadAsync()
    {
        if (IsBusy) return;
        CancelPostQueueAction();
        var urls = DownloadUrl.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (urls.Length == 0 || urls.Any(u => !MediaDownloaderService.IsSupportedUrl(u))) { Status = "Введите ссылку HTTP или HTTPS."; return; }
        IsBusy = true; conversion = new();
        var downloaded = new List<string>();
        var downloadErrors = new List<string>();
        try {
            for (var i = 0; i < urls.Length; i++) {
                conversion.Token.ThrowIfCancellationRequested();
                var index = i + 1;
                var url = urls[i];
                var progress = new Progress<DownloadProgress>(p => {
                    OverallProgress = (i * 100d + p.Percent) / urls.Length;
                    Status = urls.Length > 1 ? $"Загрузка {index} из {urls.Length}: {p.Stage} · {p.Speed} · {p.Eta}" : $"{p.Stage} · {p.Speed} · {p.Eta}";
                });
                try {
                    var result = await processing.Downloader.DownloadAsync(url, DownloadQuality, progress, conversion.Token, DownloadSubtitles);
                    downloaded.Add(result.OutputPath);
                } catch (OperationCanceledException) when (conversion.Token.IsCancellationRequested) { throw; }
                catch (Exception e) { downloadErrors.Add(Friendly(e)); }
            }
        } catch (OperationCanceledException) { Status = "Загрузка отменена."; }
        finally { conversion.Dispose(); conversion = null; IsBusy = false; }
        if (downloaded.Count > 0) {
            await ImportAsync(downloaded);
            var summary = downloaded.Count == 1 && downloadErrors.Count == 0 && Files.Any(f => string.Equals(f.Media.Path, Path.GetFullPath(downloaded[0]), StringComparison.OrdinalIgnoreCase))
                ? "Загружено и добавлено в подборку: " + downloaded[0]
                : $"Загружено файлов: {downloaded.Count} из {urls.Length}";
            Status = downloadErrors.Count > 0 ? summary + " · " + downloadErrors[0] : summary;
        } else if (downloadErrors.Count > 0) {
            Status = downloadErrors[0];
        }
    }
    [RelayCommand] private void Cancel() { unified.Resume(); IsPaused = false; conversion?.Cancel(); }
    [RelayCommand] private void Remove()
    {
        if (IsBusy || SelectedFile == null) return;
        if (HasInspectorChanges) { Status = InspectorBlockReason; return; }
        var item = SelectedFile; Files.Remove(item); SelectedFile = Files.FirstOrDefault(); OnPropertyChanged(nameof(QueueCount));
        Status = "Файл убран из подборки. Исходник на диске сохранён.";
        SaveQueue();
    }
    [RelayCommand] private void OpenOutput()
    {
        try { Directory.CreateDirectory(OutputFolder); Process.Start(new ProcessStartInfo(OutputFolder) { UseShellExecute = true }); }
        catch (Exception error) { Status = Friendly(error); }
    }
    [RelayCommand] private void OpenSource()
    {
        if (SelectedFile == null) return;
        try {
            if (!MediaEngine.IsSafeMediaPath(SelectedFile.Media.Path)) throw new InvalidOperationException("Открытие файла с этим расширением запрещено.");
            Process.Start(new ProcessStartInfo(SelectedFile.Media.Path) { UseShellExecute = true });
        }
        catch (Exception error) { Status = Friendly(error); }
    }
    [RelayCommand] private void ShowHistory()
    {
        try
        {
            var path = Path.Combine(dataFolder, "history.json");
            if (!File.Exists(path)) { Status = "История появится после первого задания."; return; }
            using var history = JsonDocument.Parse(File.ReadAllText(path));
            Status = string.Join("\n", history.RootElement.EnumerateArray().Select(row =>
                $"{Path.GetFileName(row.GetProperty("source").GetString())} — {(row.TryGetProperty("status", out var status) ? status.GetString() : "")}" +
                (row.TryGetProperty("output", out var output) && output.GetString() is { } result ? " · " + result : "") +
                (row.TryGetProperty("error", out var error) && error.GetString() is { } detail ? " · " + detail : "")));
        }
        catch (Exception error) { Status = Friendly(error); }
    }
    private Task SaveHistoryAsync() => AppendHistoryAsync(Files.Select(f => JsonSerializer.SerializeToElement(new { source = f.Media.Path, status = f.Status, output = f.ResultPath, error = f.LastError })));
    private async Task AppendHistoryAsync(IEnumerable<JsonElement> entries)
    {
        string? temporary = null;
        try {
            Directory.CreateDirectory(dataFolder);
            using var historyLock = await LockHistoryAsync();
            var destination = Path.Combine(dataFolder, "history.json");
            List<JsonElement> history = [];
            if (File.Exists(destination)) {
                try { history = JsonSerializer.Deserialize<List<JsonElement>>(await File.ReadAllTextAsync(destination)) ?? []; }
                catch (JsonException) { File.Move(destination, Path.Combine(dataFolder, $"history.corrupt-{Guid.NewGuid():N}.json")); }
            }
            history = history.Where(row => row.ValueKind == JsonValueKind.Object && row.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.String
                && new[] { "status", "output", "error" }.All(key => !row.TryGetProperty(key, out var value) || value.ValueKind is JsonValueKind.String or JsonValueKind.Null)).ToList();
            history.AddRange(entries);
            var merged = history.AsEnumerable().Reverse().DistinctBy(row => row.GetProperty("source").GetString(), StringComparer.OrdinalIgnoreCase).Take(100).Reverse().ToArray();
            temporary = Path.Combine(dataFolder, $"history.{Guid.NewGuid():N}.pending.json");
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(merged));
            File.Move(temporary, destination, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { Status += " · Не удалось сохранить историю; результат сохранён."; }
        finally { if (temporary != null) { try { File.Delete(temporary); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } } }
    }
    private async Task<FileStream> LockHistoryAsync()
    {
        for (var attempt = 0; ; attempt++) {
            try { return new FileStream(Path.Combine(dataFolder, "history.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 20) { await Task.Delay(50); }
        }
    }
    private static string Friendly(Exception error) => error is FileNotFoundException ? "Файл или медиадвижок не найден." : error.Message;
}




