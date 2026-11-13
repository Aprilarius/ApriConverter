using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    private sealed record PerformancePreferences(int Schema, int Profile, int Threads, bool AutoParallel, int Jobs, string? Encoder);
    private string? preferredEncoderId;
    [ObservableProperty] private int resourceProfileIndex = 1;
    [ObservableProperty] private decimal cpuThreads;
    [ObservableProperty] private bool autoParallel;
    [ObservableProperty] private bool isCheckingHardware;
    [ObservableProperty] private string systemCpu = "";
    [ObservableProperty] private string systemRam = "";
    [ObservableProperty] private string systemGpu = "";
    [ObservableProperty] private string systemPlatform = "";
    [ObservableProperty] private string diagnosticStatus = "Проверка кодировщиков ещё не запускалась";
    [ObservableProperty] private string benchmarkStatus = "Выберите файл и запустите короткую пробу для оценки скорости.";
    [ObservableProperty] private int activeJobs;
    [ObservableProperty] private bool compactWindow;
    public bool ShowCompressionHint => IsCompressionWorkspace && IsIdle && !CompactWindow;
    public bool ShowExecutionSummary => IsProcessing && !CompactWindow;
    public string[] ResourceProfiles { get; } = ["Фоновый", "Сбалансированный", "Производительность"];
    public string[] ParallelChoices { get; } = ["Авто", "1 файл", "2 файла", "3 файла", "4 файла"];
    public ObservableCollection<EncoderCapability> EncoderCapabilities { get; } = [];
    public int MaxCpuThreads => Environment.ProcessorCount;
    public bool CanSelectEncoder => IsIdle && !IsCheckingHardware;
    public bool CanEstimateSpeed { get { try { return IsIdle && SelectedFile != null && GetFileOptions(SelectedFile).Format != 1; } catch (ArgumentException) { return false; } } }
    public int ParallelChoiceIndex { get => AutoParallel ? 0 : Math.Clamp((int)ParallelJobs, 1, 4); set { if (IsBusy) return; AutoParallel = value == 0; if (value > 0) ParallelJobs = Math.Clamp(value, 1, 4); RefreshPerformance(); } }
    public string ResourceSummary { get { var plan = CreateResourcePlan(Math.Max(1, Files.Count)); return $"Бюджет кодека: {plan.TotalThreads} потоков CPU · одновременно до {plan.ParallelJobs} · на файл {plan.PerJob.Threads}"; } }
    public string PriorityDescription => ResourceProfileIndex switch { 0 => "Приоритет Windows: ниже обычного. Автобюджет — четверть логических процессоров.", 2 => "Приоритет Windows: выше обычного. Автобюджет — все логические процессоры.", _ => "Приоритет Windows: обычный. Автобюджет — половина логических процессоров." };
    public string ActiveJobsLabel => $"Активных заданий: {ActiveJobs}";
    public string ExecutionSummary { get; private set; } = "";
    private void InitializePerformance()
    {
        RefreshSystem();
        try {
            var path = Path.Combine(dataFolder, "performance.json");
            if (File.Exists(path)) {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (JsonSerializer.Deserialize<PerformancePreferences>(stream) is { Schema: 1 } p) {
                    ResourceProfileIndex = p.Profile is >= 0 and <= 2 ? p.Profile : 1; CpuThreads = Math.Clamp(p.Threads, 0, MaxCpuThreads);
                    AutoParallel = p.AutoParallel; ParallelJobs = Math.Clamp(p.Jobs, 1, 4); preferredEncoderId = p.Encoder;
                }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        PropertyChanged += (_, e) => {
            if (e.PropertyName is nameof(ResourceProfileIndex) or nameof(CpuThreads) or nameof(AutoParallel) or nameof(ParallelJobs) or nameof(SelectedEncoder)) { RefreshPerformance(); SavePerformance(); }
            if (e.PropertyName is nameof(IsBusy) or nameof(IsProcessing) or nameof(IsCheckingHardware) or nameof(SelectedFile) or nameof(SelectedFormat)) RefreshPerformance();
        };
        Files.CollectionChanged += (_, _) => RefreshPerformance();
    }
    private void RefreshSystem()
    {
        var snapshot = SystemSnapshot.Read();
        SystemCpu = $"{snapshot.Cpu} · {snapshot.LogicalProcessors} логических процессоров";
        SystemRam = snapshot.RamBytes > 0 ? $"{snapshot.RamBytes / 1073741824d:0.#} ГиБ RAM" : "Объём RAM не определён";
        SystemGpu = snapshot.Adapters; SystemPlatform = snapshot.Platform;
    }
    private void RefreshPerformance()
    {
        foreach (var name in new[] { nameof(ParallelChoiceIndex), nameof(ResourceSummary), nameof(PriorityDescription), nameof(CanSelectEncoder), nameof(CanEstimateSpeed), nameof(ShowExecutionSummary) }) OnPropertyChanged(name);
    }
    private void SavePerformance()
    {
        string? temp = null;
        try {
            Directory.CreateDirectory(dataFolder); var path = Path.Combine(dataFolder, "performance.json"); temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var encoder = IsCheckingHardware ? preferredEncoderId ?? SelectedEncoder?.Id : SelectedEncoder?.Id;
            File.WriteAllText(temp, JsonSerializer.Serialize(new PerformancePreferences(1, Math.Clamp(ResourceProfileIndex, 0, 2), (int)Math.Clamp(CpuThreads, 0, MaxCpuThreads), AutoParallel, Math.Clamp((int)ParallelJobs, 1, 4), encoder)));
            for (var attempt = 0; attempt < 5; attempt++) {
                try { File.Move(temp, path, true); break; }
                catch (IOException) when (attempt < 4) { Thread.Sleep(30); }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = "Не удалось сохранить настройки производительности: " + e.Message; }
        finally { if (temp != null) { try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } }
    }
    public QueueResourcePlan CreateResourcePlan(int files, bool sample = false)
    {
        var basis = QueueResourcePlan.Create(ResourceProfileIndex, (int)Math.Clamp(CpuThreads, 0, MaxCpuThreads), 1, MaxCpuThreads);
        var requested = AutoParallel ? Math.Clamp(basis.TotalThreads / 4, 1, 4) : Math.Clamp((int)ParallelJobs, 1, 4);
        return QueueResourcePlan.Create(ResourceProfileIndex, (int)Math.Clamp(CpuThreads, 0, MaxCpuThreads), sample ? 1 : Math.Min(Math.Max(1, files), requested), MaxCpuThreads);
    }
    private EncodeOptions ResolveRuntimeEncoder(EncodeOptions options)
    {
        if (options.Encoder != "auto") return options;
        if (options.Autopilot && options.TargetMegabytes != null) return options;
        var verified = Encoders.FirstOrDefault(e => e.Id is "h264_amf" or "h264_nvenc" or "h264_qsv");
        return options with { Encoder = verified?.Id ?? "libx264" };
    }
    [RelayCommand] private async Task CheckAccelerationAsync()
    {
        if (released || IsBusy) return;
        RefreshSystem(); IsBusy = true; conversion = new(); var token = conversion.Token;
        try {
            var capabilities = await new SystemDiagnostics(Path.GetDirectoryName(engine.Ffmpeg)!, CreateResourcePlan(1).PerJob).CheckEncodersAsync(new InlineProgress<string>(s => DiagnosticStatus = s), token);
            EncoderCapabilities.Clear(); foreach (var capability in capabilities) EncoderCapabilities.Add(capability);
            DiagnosticStatus = $"Проверено {capabilities.Count}: доступны {capabilities.Count(c => c.Available)}. Результат текущего сеанса.";
        } catch (OperationCanceledException) { DiagnosticStatus = "Проверка отменена. Частичные результаты не применены."; }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { DiagnosticStatus = e.Message; }
        finally { conversion.Dispose(); conversion = null; IsBusy = false; }
    }
    [RelayCommand] private async Task EstimateSpeedAsync()
    {
        if (!CanEstimateSpeed || SelectedFile is not { } item) return;
        try {
            var options = GetFileOptions(item); var previous = item.SamplePath; var watch = Stopwatch.StartNew();
            BenchmarkStatus = "Создаём пробу с текущими параметрами файла…";
            await SampleFileAsync(item, options); watch.Stop();
            if (previous == item.SamplePath || !File.Exists(item.SamplePath)) { BenchmarkStatus = "Проба не создана. Проверьте сообщение обработки."; return; }
            var full = EncodeRules.Duration(item.Media, options with { Sample = false }); var fragment = Math.Min(15, full); var seconds = watch.Elapsed.TotalSeconds;
            var estimate = seconds * full / fragment;
            static string Time(double value) => value < 60 ? $"{value:0.0} с" : MediaInfo.FormatDuration(value);
            BenchmarkStatus = $"Проба {fragment:0.#} с обработана за {seconds:0.#} с ({fragment / Math.Max(.01, seconds):0.##}×). Ориентир всего диапазона: {Time(estimate * .7)}–{Time(estimate * 1.3)}. Зависит от содержимого и нагрузки; это не гарантия.";
        } catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException) { BenchmarkStatus = e.Message; }
    }
    partial void OnActiveJobsChanged(int value) => OnPropertyChanged(nameof(ActiveJobsLabel));
    partial void OnCompactWindowChanged(bool value) { OnPropertyChanged(nameof(ShowCompressionHint)); OnPropertyChanged(nameof(ShowExecutionSummary)); }
}
