using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class StressChecks
{
    public static async Task<int> RunLongMediaAsync(string tools, string root)
    {
        var resources = new EncodingResources(Math.Min(4, Environment.ProcessorCount), ProcessPriorityClass.BelowNormal);
        var probe = new MediaEngine(tools, resources: resources);
        var engine = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(root, "state"), Path.Combine(root, "downloads")));
        var results = new List<object>(); var failures = 0;
        foreach (var scenario in new[] { (Name: "4k_180s_24fps_full_export", Width: 3840, Height: 2160, Fps: 24, Seconds: 180), (Name: "8k_60s_12fps_full_export", Width: 7680, Height: 4320, Fps: 12, Seconds: 60) }) {
            var watch = Stopwatch.StartNew(); Console.WriteLine("RUN " + scenario.Name);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6)); var token = timeout.Token;
            try {
                var source = Path.Combine(root, scenario.Name + ".mkv");
                await probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-filter_threads", "4", "-f", "lavfi", "-i", $"testsrc2=s={scenario.Width}x{scenario.Height}:r={scenario.Fps}:d={scenario.Seconds}", "-c:v", "libx264", "-threads", "4", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-g", "48", source], token);
                var info = await probe.ProbeAsync(source, token);
                using var beforeStream = File.OpenRead(source); var before = SHA256.HashData(beforeStream); beforeStream.Close();
                async Task<int> Packets(string path) {
                    var text = await probe.RunToolAsync(probe.Ffprobe, ["-v", "error", "-select_streams", "V:0", "-count_packets", "-show_entries", "stream=nb_read_packets", "-of", "csv=p=0", path], token);
                    return int.Parse(text.Trim(), CultureInfo.InvariantCulture);
                }
                var expected = scenario.Fps * scenario.Seconds;
                if (info.Width != scenario.Width || info.Height != scenario.Height || Math.Abs(info.Duration - scenario.Seconds) > .1 || await Packets(source) != expected) throw new Exception("Long fixture dimensions/duration/frame packets invalid");
                var folder = Path.Combine(root, scenario.Name);
                var output = await engine.EncodeAsync(info, new(folder, Quality: 27, Resolution: "1920 × 1080", Preset: "Turbo"), null, token, resources);
                var result = await probe.ProbeAsync(output, token);
                await probe.ValidateMp4Async(output, scenario.Seconds, token);
                if (result.Width != 1920 || result.Height != 1080 || await Packets(output) < expected - 1) throw new Exception("Full export lost dimensions/frame packets");
                using var afterStream = File.OpenRead(source);
                if (!before.SequenceEqual(SHA256.HashData(afterStream)) || Directory.EnumerateFileSystemEntries(folder).Any(path => Path.GetFileName(path).StartsWith(".apri", StringComparison.Ordinal))) throw new Exception("Source changed/staging leaked");
                results.Add(new { name = scenario.Name, passed = true, inputBytes = info.Bytes, outputBytes = result.Bytes, inputPackets = expected, inputDuration = info.Duration, seconds = watch.Elapsed.TotalSeconds });
                Console.WriteLine("PASS " + scenario.Name);
            } catch (Exception error) { failures++; results.Add(new { name = scenario.Name, passed = false, seconds = watch.Elapsed.TotalSeconds, error = error.ToString() }); Console.WriteLine("FAIL " + scenario.Name + ": " + error.Message); }
            File.WriteAllText(Path.Combine(root, "stress-results.json"), JsonSerializer.Serialize(new { failures, checks = results, cpuThreadsPerJob = resources.Threads, consumer = typeof(MediaEngine).Assembly.Location }, new JsonSerializerOptions { WriteIndented = true }));
        }
        return failures == 0 ? 0 : 1;
    }
    public static async Task<int> RunAsync(string tools, string root)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Stress profile targets Windows x64.");
        var resources = new EncodingResources(Math.Min(4, Environment.ProcessorCount), ProcessPriorityClass.BelowNormal);
        var engine = new MediaEngine(tools, resources: resources);
        var unified = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(root, "state"), Path.Combine(root, "downloads")));
        var fixtures = Path.Combine(root, "fixtures"); Directory.CreateDirectory(fixtures);
        var results = new List<object>(); var failures = 0;
        async Task Case(string name, Func<CancellationToken, Task> action)
        {
            Console.WriteLine("RUN " + name); var watch = Stopwatch.StartNew();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            try { await action(timeout.Token); results.Add(new { name, passed = true, seconds = watch.Elapsed.TotalSeconds }); Console.WriteLine("PASS " + name); }
            catch (Exception error) { failures++; results.Add(new { name, passed = false, seconds = watch.Elapsed.TotalSeconds, error = error.ToString() }); Console.WriteLine("FAIL " + name + ": " + error.Message); }
            File.WriteAllText(Path.Combine(root, "stress-results.json"), JsonSerializer.Serialize(new { failures, checks = results, cpuThreadsPerJob = resources.Threads, consumer = typeof(MediaEngine).Assembly.Location }, new JsonSerializerOptions { WriteIndented = true }));
        }
        async Task<string> Generate(string name, string filter, params string[] extra)
        {
            var path = Path.Combine(fixtures, name + ".mkv");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-filter_threads", "4", "-f", "lavfi", "-i", filter,
                ..extra, "-c:v", "libx264", "-threads", "4", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-g", "48", path], timeout.Token);
            return path;
        }
        static void Check(bool value, string message) { if (!value) throw new Exception(message); }
        static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
        static void Clean(string folder) => Check(!Directory.EnumerateFileSystemEntries(folder).Any(path => Path.GetFileName(path).StartsWith(".apri", StringComparison.Ordinal)), "Unfinished job/staging remains");
        var fourK = await Generate("4k-6s", "testsrc2=s=3840x2160:r=24:d=6");
        var eightK = await Generate("8k-2s", "testsrc2=s=7680x4320:r=12:d=2");
        var vfr = await Generate("vfr-120s", "testsrc2=s=640x360:r=30:d=120", "-vf", @"select=not(mod(n\,3))+not(mod(n\,5))", "-fps_mode", "vfr");
        var hour = await Generate("timeline-1hour", "color=blue:s=320x180:r=1:d=3600");
        var infos = new List<MediaInfo>(); foreach (var path in new[] { fourK, eightK, vfr, hour }) infos.Add(await engine.ProbeAsync(path));
        var hashes = new[] { fourK, eightK, vfr, hour }.ToDictionary(path => path, Hash);
        File.WriteAllText(Path.Combine(root, "fixtures.json"), JsonSerializer.Serialize(infos.Select(info => new { info.Path, info.Width, info.Height, info.Duration, info.Bytes, info.FrameRate }), new JsonSerializerOptions { WriteIndented = true }));
        await Case("4k_native_legacy_mp4_seek", async token => {
            var folder = Path.Combine(root, "4k-native"); var result = await engine.EncodeAsync(infos[0], new(folder, End: 2), null, token);
            var output = await engine.ProbeAsync(result, token); Check(output.Width == 3840 && output.Height == 2160, "4K dimensions lost");
            await engine.ValidateMp4Async(result, 2, token); Clean(folder);
        });
        await Case("8k_scaled_extended_mp4_seek_and_thumbnail", async token => {
            Check(infos[1].Width == 7680 && infos[1].Height == 4320, "8K fixture invalid");
            var folder = Path.Combine(root, "8k-scaled");
            var thumbnail = await engine.ThumbnailAsync(infos[1], Path.Combine(root, "thumbnails"), token); Check(thumbnail != null && File.Exists(thumbnail), "8K thumbnail failed");
            var result = await unified.EncodeAsync(infos[1], new(folder, Resolution: "1920 × 1080", Preset: "Turbo"), null, token, resources);
            var output = await engine.ProbeAsync(result, token); Check(output.Width == 1920 && output.Height == 1080, "8K downscale incorrect");
            await engine.ValidateMp4Async(result, infos[1].Duration, token); Clean(folder);
        });
        foreach (var extended in new[] { false, true }) await Case("vfr_120s_" + (extended ? "extended" : "legacy"), async token => {
            var folder = Path.Combine(root, extended ? "vfr-extended" : "vfr-legacy");
            var result = await unified.EncodeAsync(infos[2], new(folder, Preset: extended ? "Turbo" : "Balanced"), null, token, resources);
            await engine.ValidateMp4Async(result, infos[2].Duration, token); Clean(folder);
        });
        await Case("hour_timeline_seek_near_end", async token => {
            Check(infos[3].Duration >= 3599, "Hour fixture invalid"); var folder = Path.Combine(root, "hour-trim");
            var result = await engine.EncodeAsync(infos[3], new(folder, Start: 3590, End: 3599), null, token);
            await engine.ValidateMp4Async(result, 9, token); Clean(folder);
        });
        await Case("rotation_and_anamorphic_display_aspect", async token => {
            var original = Path.Combine(fixtures, "sar.mp4"); var rotated = Path.Combine(fixtures, "rotated.mp4");
            await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=3,setsar=4/3", "-c:v", "libx264", original], token);
            await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-display_rotation", "90", "-i", original, "-c", "copy", rotated], token);
            using var fixture = JsonDocument.Parse(await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-select_streams", "V:0", "-show_entries", "stream_side_data=rotation", "-of", "json", rotated], token));
            Check(fixture.RootElement.GetProperty("streams")[0].GetProperty("side_data_list")[0].GetProperty("rotation").GetInt32() == 90, "Rotation fixture has no 90-degree display matrix");
            var info = await engine.ProbeAsync(rotated, token);
            foreach (var extended in new[] { false, true }) {
                var folder = Path.Combine(root, extended ? "rotation-extended" : "rotation-legacy");
                var result = await unified.EncodeAsync(info, new(folder, Preset: extended ? "Turbo" : "Balanced"), null, token, resources);
                using var json = JsonDocument.Parse(await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-select_streams", "V:0", "-show_entries", "stream=display_aspect_ratio", "-of", "json", result], token));
                var ratio = json.RootElement.GetProperty("streams")[0].GetProperty("display_aspect_ratio").GetString()!.Split(':');
                Check(Math.Abs(double.Parse(ratio[0], CultureInfo.InvariantCulture) / double.Parse(ratio[1], CultureInfo.InvariantCulture) - 9d / 16) < .02, "Rotation/SAR changed display aspect ratio");
                await engine.ValidateMp4Async(result, 3, token); Clean(folder);
            }
        });
        await Case("parallel_4k_cancel_one_keep_other", async token => {
            var folder = Path.Combine(root, "parallel"); using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token); var observed = false;
            var progress = new InlineProgress<EncodeProgress>(value => { if (value.Percent is > 0 and < 99) { observed = true; cancel.Cancel(); } });
            async Task Cancelled() {
                try { await unified.EncodeAsync(infos[0], new(folder), progress, cancel.Token, resources); throw new Exception("Cancellation ignored"); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested && !token.IsCancellationRequested) { }
            }
            var other = unified.EncodeAsync(infos[1], new(folder, Resolution: "1280 × 720", Preset: "Turbo"), null, token, resources);
            await Task.WhenAll(Cancelled(), other); Check(observed, "Cancellation was not injected during work");
            await engine.ValidateMp4Async(await other, infos[1].Duration, token); Check(Directory.EnumerateFiles(folder, "*.mp4").Count() == 1, "Cancelled job published output"); Clean(folder);
        });
        await Case("writer_crash_mid_encode_cleans_partial_and_recovers", async token => {
            var folder = Path.Combine(root, "writer-crash"); Directory.CreateDirectory(folder); var sentinel = Path.Combine(folder, "keep.txt"); File.WriteAllText(sentinel, "keep");
            var killed = false;
            var progress = new InlineProgress<EncodeProgress>(value => {
                if (killed || value.Percent is <= 0 or >= 90) return;
                foreach (var child in Process.GetProcessesByName("ffmpeg")) using (child) {
                    if (Parent(child) != Environment.ProcessId || !string.Equals(child.MainModule?.FileName, engine.Ffmpeg, StringComparison.OrdinalIgnoreCase)) continue;
                    child.Kill(true); killed = true;
                }
            });
            try { await engine.EncodeAsync(infos[2], new(folder), progress, token); throw new Exception("Writer failure was not rejected"); }
            catch (InvalidOperationException) when (killed) { }
            Check(killed && !Directory.EnumerateFiles(folder, "*.mp4").Any() && File.ReadAllText(sentinel) == "keep", "Writer failure damaged/published output"); Clean(folder);
            var recovered = await engine.EncodeAsync(infos[2], new(folder, End: 1), null, token); await engine.ValidateMp4Async(recovered, 1, token); Clean(folder);
        });
        await Case("corruption_before_publish_is_rejected", async token => {
            var folder = Path.Combine(root, "corruption"); var injected = false;
            var progress = new InlineProgress<EncodeProgress>(value => {
                if (!value.Detail.Contains("Проверка видеодорожки", StringComparison.Ordinal)) return;
                var stage = Directory.EnumerateDirectories(folder, ".apri-job-*").Single();
                var staged = Path.Combine(stage, "output.mp4"); using var stream = new FileStream(staged, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                stream.Write([0, 0, 0, 4]); injected = true;
            });
            try { await engine.EncodeAsync(infos[2], new(folder, End: 1), progress, token); throw new Exception("Corrupt output accepted"); }
            catch (InvalidOperationException) when (injected) { }
            Check(injected && !Directory.EnumerateFiles(folder, "*.mp4").Any(), "Corrupted output published"); Clean(folder);
        });
        await Case("unwritable_output_path_preserves_existing_file", async token => {
            var path = Path.Combine(root, "not-a-directory"); File.WriteAllText(path, "user-owned-test-sentinel"); var rejected = false;
            try { await engine.EncodeAsync(infos[0], new(path, End: 1), null, token); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { rejected = true; }
            Check(rejected && File.ReadAllText(path) == "user-owned-test-sentinel", "Invalid output path damaged an existing file");
        });
        await Case("all_sources_unchanged_no_owned_children", _ => {
            foreach (var pair in hashes) Check(Hash(pair.Key) == pair.Value, "Source changed: " + pair.Key);
            foreach (var child in Process.GetProcessesByName("ffmpeg")) using (child) Check(Parent(child) != Environment.ProcessId, "Owned FFmpeg still running");
            return Task.CompletedTask;
        });
        Console.WriteLine($"STRESS completed={results.Count} failed={failures}"); return failures == 0 ? 0 : 1;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BasicInfo { public nint Reserved, Peb, Reserved2, Reserved3, Pid, ParentPid; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int infoClass, ref BasicInfo info, int length, out int returned);
    private static long Parent(Process process)
    {
        try { var info = new BasicInfo(); return NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<BasicInfo>(), out _) == 0 ? info.ParentPid.ToInt64() : -1; }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { return -1; }
    }
}
