using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class Program
{
    [STAThread] public static int Main(string[] args)
    {
        var tools = Path.GetFullPath(args[0]); var root = Path.GetFullPath(args[1]); Directory.CreateDirectory(root);
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var results = new List<object>(); var failed = 0;
        void Case(string name, Func<Task> test) {
            try { Pump(test()); results.Add(new { name, passed = true, error = "" }); Console.WriteLine("PASS " + name); }
            catch (Exception e) { failed++; results.Add(new { name, passed = false, error = e.ToString() }); Console.WriteLine("FAIL " + name + ": " + e.Message); }
        }
        static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
        var legacy = new MediaEngine(tools);
        var engine = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(root, "engine-state"), Path.Combine(root, "downloads")));
        var source = Path.Combine(root, "minute.mkv");
        Pump(legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=25:duration=60", "-f", "lavfi", "-i", "sine=duration=60", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "pcm_s16le", source]));
        var mediaTask = legacy.ProbeAsync(source); Pump(mediaTask); var media = mediaTask.Result;
        Case("duration_over_24_hours", () => { Require((media with { Duration = 90061 }).Length == "25:01:01", "Total hours wrapped after 24h"); return Task.CompletedTask; });
        var queuePath = Path.Combine(root, "queue.json"); var store = new QueueStore(queuePath);
        Case("null_default_output_rejected", () => {
            store.Save(new(1, new(null!), 1, [])); Require(store.Load() == null, "Invalid defaults reached UI"); return Task.CompletedTask;
        });
        Case("corrupt_file_profile_is_ignored", () => {
            var profiles = new QueueStore(Path.Combine(root, "profile-queue.json"));
            profiles.Save(new(1, new(root), 1, [new(source, null, null, new(root, Encoder: null!))]));
            Require(profiles.Load()?.Files.Single().Profile == null, "Null encoder persisted in profile"); return Task.CompletedTask;
        });
        Case("advanced_odd_dimensions_encode", async () => {
            var odd = Path.Combine(root, "odd.mkv");
            await legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=161x91:rate=25:duration=1", "-c:v", "ffv1", odd]);
            var result = await engine.EncodeAsync(await legacy.ProbeAsync(odd), new(root, Preset: "Turbo"), null, default);
            var info = await legacy.ProbeAsync(result); Require(info.Width == 160 && info.Height == 90, "Unexpected even dimensions");
        });
        Case("sample_uses_full_range_bitrate_budget", async () => {
            var result = await engine.EncodeAsync(media, new(root, TargetMegabytes: 6, Sample: true, Preset: "Turbo"), null, default);
            var info = await legacy.ProbeAsync(result);
            Require(Math.Abs(info.Duration - 15) < .5 && new FileInfo(result).Length < 1_850_000, "Sample incorrectly spends the entire 60-second budget on 15 seconds");
        });
        Case("failed_downloader_start_removes_job", async () => {
            var fakeTools = Path.Combine(root, "fake-tools"); Directory.CreateDirectory(fakeTools);
            foreach (var file in new[] { "yt-dlp.exe", "deno.exe", "ffmpeg.exe" }) File.WriteAllBytes(Path.Combine(fakeTools, file), []);
            var downloader = new ProcessingContext(fakeTools, Path.Combine(root, "fake-state"), Path.Combine(root, "fake-downloads")).Downloader;
            try { await downloader.DownloadAsync("https://example.com/video", "1080p", null, default); } catch (System.ComponentModel.Win32Exception) { }
            Require(!Directory.EnumerateDirectories(downloader.OutputFolder, ".nexa-download-*").Any() && !downloader.HasActiveJobs, "Owned job directory leaked after process start failure");
        });
        Case("silent_sample_spends_video_budget_without_phantom_audio", async () => {
            var silent = Path.Combine(root, "silent.mkv");
            await legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-y", "-i", source, "-an", "-c:v", "copy", silent]);
            var result = await engine.EncodeAsync(await legacy.ProbeAsync(silent), new(root, TargetMegabytes: 6, Sample: true, Preset: "Turbo"), null, default);
            var bytes = new FileInfo(result).Length;
            Require(bytes is > 1_350_000 and < 1_700_000, "Silent video incorrectly reserves bitrate for an absent audio track: " + bytes);
        });
        Case("local_probe_blocks_network_protocol", async () => {
            try { await legacy.RunToolAsync(legacy.Ffprobe, ["-v", "error", "-i", "http://127.0.0.1:1/segment.ts"]); throw new Exception("Network protocol accepted"); }
            catch (InvalidOperationException e) { Require(e.Message.Contains("not on whitelist", StringComparison.OrdinalIgnoreCase), "Expected explicit protocol rejection: " + e.Message); }
        });
        Case("deleted_export_can_be_created_again", async () => {
            var vm = new MainViewModel(tools, Path.Combine(root, "repeat-state")) { OutputFolder = Path.Combine(root, "repeat"), TrimEnd = "1" };
            try {
                await vm.ImportAsync([source]); await vm.ConvertCommand.ExecuteAsync(null);
                var output = vm.Files.Single().ResultPath; Require(output != null && File.Exists(output), vm.Status);
                File.Delete(output!); await vm.ConvertCommand.ExecuteAsync(null);
                Require(File.Exists(vm.Files.Single().ResultPath), "Deleted completed result was skipped");
            } finally { vm.ReleaseResources(); }
        });
        Case("corrupt_history_recovers_without_losing_backup", async () => {
            var state = Path.Combine(root, "history-state"); Directory.CreateDirectory(state); File.WriteAllText(Path.Combine(state, "history.json"), "{broken");
            var vm = new MainViewModel(tools, state) { OutputFolder = Path.Combine(root, "history-export"), TrimEnd = "1" };
            try {
                await vm.ImportAsync([source]); await vm.ConvertCommand.ExecuteAsync(null);
                using var history = JsonDocument.Parse(File.ReadAllText(Path.Combine(state, "history.json")));
                Require(history.RootElement.GetArrayLength() == 1 && Directory.EnumerateFiles(state, "history.corrupt-*.json").Any(), "History recovery or original backup missing");
            } finally { vm.ReleaseResources(); }
        });
        Case("released_window_does_not_initialize", async () => {
            var vm = new MainViewModel(tools, Path.Combine(root, "released-state")); vm.ReleaseResources();
            var initialization = vm.InitializeAsync([]); var immediate = initialization.IsCompleted; await initialization;
            Require(immediate && vm.Encoders.Count == 1, "Released window started hardware detection");
        });
        Case("shared_encode_rules_and_opacity_guards", () => {
            Require(EncodeRules.MinimumTargetMegabytes(60, 1) == 3, "Unexpected minimum target MB calculation");
            Require(!EncodeRules.UsesExtendedPipeline(0, "Same as source", "Same as source", "Balanced", false), "Standard H264 falsely marked extended");
            Require(EncodeRules.UsesExtendedPipeline(2, "Same as source", "Same as source", "Balanced", false), "HEVC should use extended pipeline");
            Require(EncodeRules.SameResultOptions(new(root, ToneMapHdr: null), new(root, ToneMapHdr: true), isHdr: false), "SDR result invalidated by ToneMapHdr");
            Require(!EncodeRules.SameResultOptions(new(root, ToneMapHdr: false), new(root, ToneMapHdr: true), isHdr: true), "HDR result failed to detect ToneMapHdr change");
            var vm = new MainViewModel(tools, Path.Combine(root, "opacity-state"));
            try { vm.GlassIntensity = double.NaN; Require(double.IsFinite(vm.WindowOpacity) && vm.WindowOpacity == 1.0 && vm.TransparencyDisplay.StartsWith("0%"), "NaN GlassIntensity broke WindowOpacity"); }
            finally { vm.ReleaseResources(); }
            return Task.CompletedTask;
        });
        File.WriteAllText(Path.Combine(root, "alpha-results.json"), JsonSerializer.Serialize(new { passed = results.Count - failed, failed, results }, new JsonSerializerOptions { WriteIndented = true }));
        return failed == 0 ? 0 : 1;
    }
    private static void Pump(Task task) {
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        if (!task.IsCompleted) throw new TimeoutException(); task.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
    }
}
