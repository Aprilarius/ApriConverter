using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class Program
{
    private static readonly List<string> checks = [];
    [STAThread] public static void Main(string[] args)
    {
        var tools = Path.GetFullPath(args[0]); var root = Path.GetFullPath(args[1]); Directory.CreateDirectory(root);
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var p = QueueResourcePlan.Create(1, 0, 4, 16); Check(p.TotalThreads == 8 && p.ParallelJobs == 4 && p.PerJob.Threads == 2 && p.PerJob.Priority == ProcessPriorityClass.Normal, "balanced_budget_is_shared_between_four_jobs");
        p = QueueResourcePlan.Create(0, 0, 4, 8); Check(p.TotalThreads == 2 && p.ParallelJobs == 2 && p.PerJob.Threads == 1 && p.PerJob.Priority == ProcessPriorityClass.BelowNormal, "background_limits_concurrency_to_available_budget");
        p = QueueResourcePlan.Create(2, 0, 4, 16); Check(p.TotalThreads == 16 && p.PerJob.Threads == 4 && p.PerJob.Priority == ProcessPriorityClass.AboveNormal, "performance_budget_and_priority_are_explicit");
        p = QueueResourcePlan.Create(2, 3, 4, 16); Check(p.TotalThreads == 3 && p.ParallelJobs == 3 && p.PerJob.Threads == 1, "manual_thread_budget_overrides_automatic_profile");
        p = QueueResourcePlan.Create(2, 500, 500, 1); Check(p.TotalThreads == 1 && p.ParallelJobs == 1, "plan_is_safe_on_a_single_processor_system");
        var engine = new MediaEngine(tools); var source = Path.Combine(root, "source.mkv");
        Pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=960x540:rate=30:duration=8", "-f", "lavfi", "-i", "sine=duration=8", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", source]));
        var probe = engine.ProbeAsync(source); Pump(probe); var media = probe.Result;
        var unified = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(root, "engine-state"), Path.Combine(root, "downloads")));
        var threads = Math.Min(2, Environment.ProcessorCount); var resources = new EncodingResources(threads, ProcessPriorityClass.BelowNormal);
        string RunObserved(EncodeOptions options) {
            var before = Process.GetProcessesByName("ffmpeg").Select(proc => { using (proc) return proc.Id; }).ToHashSet();
            var operation = unified.EncodeAsync(media, options, null, default, resources);
            var observed = false; var deadline = DateTime.UtcNow.AddSeconds(12);
            while (!operation.IsCompleted && DateTime.UtcNow < deadline) {
                foreach (var proc in Process.GetProcessesByName("ffmpeg")) using (proc) { try { if (!before.Contains(proc.Id) && proc.PriorityClass == ProcessPriorityClass.BelowNormal) observed = true; } catch (InvalidOperationException) { } }
                Dispatcher.UIThread.RunJobs(); Thread.Sleep(5);
            }
            Pump(operation); Check(observed, options.Preset == "Balanced" ? "legacy_process_really_runs_at_requested_windows_priority" : "extended_process_really_runs_at_requested_windows_priority");
            var text = Encoding.ASCII.GetString(File.ReadAllBytes(operation.Result));
            Check(text.Contains("threads=" + threads + " "), options.Preset == "Balanced" ? "legacy_x264_bitstream_confirms_encoder_threads" : "extended_x264_bitstream_confirms_encoder_threads");
            return operation.Result;
        }
        RunObserved(new(root, Quality: 25)); RunObserved(new(root, Quality: 25, Preset: "Best quality"));
        var hevc = unified.EncodeAsync(media, new(root, Format: 2, Preset: "Turbo", End: 1), null, default, resources); Pump(hevc);
        var hevcText = Encoding.ASCII.GetString(File.ReadAllBytes(hevc.Result)); Check(hevcText.Contains("frame-threads=1"), "hevc_frame_thread_count_is_explicit_in_real_bitstream");
        var vm = new MainViewModel(tools, Path.Combine(root, "state")) { ThemeChoice = "Светлая", OutputFolder = Path.Combine(root, "exports") };
        Pump(vm.InitializeAsync([])); Pump(vm.ImportAsync([source]));
        var window = new MainWindow { DataContext = vm, Width = 1120, Height = 840 }; window.Show(); Drain();
        Check(window.FindControl<Button>("CompressionTaskButton") != null && window.FindControl<ComboBox>("QueueParallelBox") != null, "compression_and_parallel_controls_are_visible_on_main_screen");
        vm.EnterCompressionCommand.Execute(null); Drain(); Check(vm.IsCompressionWorkspace && vm.FlowAction.StartsWith("Сжать") && vm.IsSizeMode, "compression_task_exposes_target_mode_and_compress_action");
        Capture(window, root, "compression-light.png");
        window.Width = 760; window.Height = 520; Drain();
        Check(window.FindControl<ListBox>("QueueList")!.Bounds.Height >= 60 && window.FindControl<Button>("RunQueueButton")!.TranslatePoint(new Point(0,46),window)!.Value.Y <= 520, "compression_layout_fits_small_desktop");
        vm.IsBusy = true; vm.IsProcessing = true; Drain();
        Check(window.FindControl<Button>("CancelQueueButton")!.IsEffectivelyVisible && window.FindControl<ListBox>("QueueList")!.Bounds.Height >= 60, "compact_running_queue_keeps_cancel_and_file_list_visible");
        vm.IsProcessing = false; vm.IsBusy = false; window.Width = 1120; window.Height = 840; Drain();
        vm.EnterConversionCommand.Execute(null); Check(vm.IsConversionTask && vm.SelectedMode == 0, "conversion_task_returns_to_quality_mode");
        var own = new EncodeOptions(vm.OutputFolder, Quality: 29, Format: 2); vm.CommitOptions(vm.Files[0], own); vm.EnterCompressionCommand.Execute(null);
        Check(vm.Files[0].Profile == own, "switching_task_does_not_silently_destroy_file_profiles"); vm.ResetFileOptions(vm.Files[0]); vm.EnterConversionCommand.Execute(null);
        vm.ResourceProfileIndex = 0; vm.CpuThreads = threads; vm.ParallelChoiceIndex = 2; vm.SelectedEncoder = vm.Encoders.First(e => e.Id == "auto");
        var toolsWindow = new ToolsWindow(1) { DataContext = vm }; toolsWindow.Show(); Drain(); var view = toolsWindow.GetVisualDescendants().OfType<PerformanceView>().Single();
        Check(ReferenceEquals(view.FindControl<ComboBox>("GlobalEncoderBox")!.SelectedItem, vm.SelectedEncoder) && view.FindControl<NumericUpDown>("CpuThreadsInput")!.Value == threads, "settings_bind_real_encoder_and_thread_budget");
        Capture(toolsWindow, root, "performance-settings.png");
        Pump(vm.CheckAccelerationCommand.ExecuteAsync(null));
        Check(vm.EncoderCapabilities.Any(c => c.Encoder == "libx264" && c.Available) && vm.EncoderCapabilities.Any(c => c.Encoder == "libx265"), "diagnostics_reports_real_cpu_codec_probes");
        Check(vm.EncoderCapabilities.All(c => !string.IsNullOrWhiteSpace(c.Detail)) && !vm.IsBusy, "diagnostics_preserves_probe_results_and_returns_to_idle");
        var countBeforeCancel = vm.EncoderCapabilities.Count; var cancelledCheck = vm.CheckAccelerationCommand.ExecuteAsync(null); vm.CancelCommand.Execute(null); Pump(cancelledCheck);
        Check(!vm.IsBusy && vm.DiagnosticStatus.Contains("отменена") && vm.EncoderCapabilities.Count == countBeforeCancel, "cancelling_diagnostics_keeps_previous_complete_results_and_releases_busy_state");
        foreach (var capability in vm.EncoderCapabilities.Where(c => c.Available && (c.Encoder.StartsWith("hevc_") || c.Encoder.StartsWith("av1_")))) {
            var h264Id = capability.Encoder.Replace("hevc_", "h264_").Replace("av1_", "h264_");
            var format = capability.Encoder.StartsWith("hevc_") ? 2 : 3;
            var gpu = unified.EncodeAsync(media, new(root, Encoder: h264Id, TargetMegabytes: 1, Format: format, Preset: "Turbo", End: 1), null, default, resources); Pump(gpu);
            var tag = engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-select_streams", "V:0", "-show_entries", "stream_tags=encoder", "-of", "json", gpu.Result]); Pump(tag);
            Check(tag.Result.Contains(capability.Encoder), "available_gpu_codec_really_encodes_in_full_pipeline_" + capability.Encoder);
        }
        if (vm.EncoderCapabilities.Any(c => c.Available && c.Encoder.StartsWith("hevc_"))) {
            var autoPlan = unified.EncodeAsync(media, new(root, Encoder: "auto", TargetMegabytes: 1, Format: 2, Preset: "Turbo", End: 1, Autopilot: true), null, default, resources); Pump(autoPlan);
            using var cachedPlan = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "engine-state", "performance-profile.json")));
            Check(File.Exists(autoPlan.Result) && cachedPlan.RootElement.GetProperty("HardwareFingerprint").GetString()!.Contains("Threads:" + threads + "|Priority:BelowNormal"), "autopilot_cache_is_bound_to_requested_thread_and_priority_policy");
        }
        Check(vm.SystemCpu.Length > 3 && vm.SystemRam.Contains("RAM") && vm.SystemGpu.Length > 3, "system_information_contains_real_cpu_memory_and_adapters");
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().First(); scroll.Offset = new Vector(0, 590); Drain(); Capture(toolsWindow, root, "system-diagnostics.png"); toolsWindow.Close();
        vm.TrimEnd = "1"; Pump(vm.ConvertCommand.ExecuteAsync(null)); Check(vm.Files[0].Status == "Готово" && vm.Files[0].ResultOptions?.Encoder == "auto", "automatic_encoder_choice_exports_and_preserves_auto_preference");
        vm.SelectedEncoder = vm.Encoders.First(e => e.Id == "libx264"); vm.TrimEnd = "1";
        Pump(vm.EstimateSpeedCommand.ExecuteAsync(null)); Check(vm.BenchmarkStatus.Contains("Проба") && vm.BenchmarkStatus.Contains("Ориентир") && File.Exists(vm.SelectedFile!.SamplePath), "speed_estimate_is_based_on_a_real_selected_file_sample"); Pump(vm.ClosePreviewAsync());
        vm.ApplyDefaultsToAll(); vm.CpuThreads = threads; vm.ParallelChoiceIndex = 2; vm.TrimEnd = "2";
        var other = Path.Combine(root, "second.mkv"); File.Copy(source, other, true); Pump(vm.ImportAsync([other]));
        var peak = 0; vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ActiveJobs)) peak = Math.Max(peak, vm.ActiveJobs); };
        Pump(vm.ConvertCommand.ExecuteAsync(null));
        Check(vm.Files.All(f => f.Status == "Готово") && peak == Math.Min(2, threads), "actual_parallel_queue_obeys_shared_budget_and_finishes_all_files");
        Check(vm.ActiveJobs == 0 && vm.ExecutionSummary.Contains("на файл"), "active_job_counter_and_execution_plan_are_truthful");
        vm.AutoParallel = true; Check(vm.ParallelChoiceIndex == 0 && vm.CreateResourcePlan(100).ParallelJobs <= 4, "automatic_parallelism_is_bounded");
        vm.SelectedEncoder = vm.Encoders.First(e => e.Id == "auto"); window.Close();
        var restored = new MainViewModel(tools, Path.Combine(root, "state")); Pump(restored.InitializeAsync([]));
        Check(restored.ResourceProfileIndex == 0 && restored.CpuThreads == threads && restored.AutoParallel && restored.SelectedEncoder?.Id == "auto", "performance_preferences_survive_restart"); restored.ReleaseResources();
        var corrupt = Path.Combine(root, "corrupt"); Directory.CreateDirectory(corrupt); File.WriteAllText(Path.Combine(corrupt, "performance.json"), "{broken"); var fallback = new MainViewModel(tools, corrupt); Check(fallback.ResourceProfileIndex == 1 && fallback.CpuThreads == 0, "corrupt_performance_settings_fall_back_safely"); fallback.ReleaseResources();
        var invalid = Path.Combine(root, "invalid-settings"); Directory.CreateDirectory(invalid); File.WriteAllText(Path.Combine(invalid, "performance.json"), JsonSerializer.Serialize(new { Schema = 1, Profile = 999, Threads = -4, AutoParallel = false, Jobs = 1000, Encoder = "unavailable_gpu" }));
        var safe = new MainViewModel(tools, invalid); Pump(safe.InitializeAsync([])); Check(safe.ResourceProfileIndex == 1 && safe.CpuThreads == 0 && safe.ParallelJobs == 4 && safe.SelectedEncoder?.Id == "libx264" && safe.HardwareStatus.Contains("недоступен"), "invalid_settings_and_missing_saved_gpu_are_safely_normalized"); safe.ReleaseResources();
        File.WriteAllText(Path.Combine(root, "performance-results.json"), JsonSerializer.Serialize(new { passed = checks.Count, checks, capabilities = vm.EncoderCapabilities, consumer = typeof(MainWindow).Assembly.Location }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("COMPLETE: " + checks.Count + " performance checks passed");
    }
    private static void Check(bool condition, string name) { if (!condition) throw new Exception(name); checks.Add(name); Console.WriteLine("PASS " + name); }
    private static void Drain() => Dispatcher.UIThread.RunJobs();
    private static void Pump(Task task) { var end = DateTime.UtcNow.AddSeconds(180); while (!task.IsCompleted && DateTime.UtcNow < end) { Drain(); Thread.Sleep(5); } if (!task.IsCompleted) throw new TimeoutException(); task.GetAwaiter().GetResult(); Drain(); }
    private static void Capture(Window window, string root, string name) { Drain(); using var bitmap = window.CaptureRenderedFrame()!; bitmap.Save(Path.Combine(root, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); }
}
