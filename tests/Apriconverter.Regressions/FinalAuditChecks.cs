using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class FinalAuditChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "final-audit"); Directory.CreateDirectory(folder);
        var engine = new MediaEngine(tools);
        var source = Path.Combine(folder, "source.mkv");
        engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=4", "-f", "lavfi", "-i", "sine=d=4", "-f", "lavfi", "-i", "sine=frequency=880:d=4", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-g", "25", "-bf", "0", "-threads", "2", "-c:a", "aac", "-metadata:s:a:0", "title=Русский звук", source]).GetAwaiter().GetResult();
        var metadata = Path.Combine(folder, "chapters.ffmetadata");
        File.WriteAllText(metadata, ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=2000\ntitle=Opening\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=2000\nEND=4000\ntitle=Second\n");
        var chaptered = Path.Combine(folder, "chaptered.mp4");
        engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-f", "ffmetadata", "-i", metadata, "-map", "0", "-map_chapters", "1", "-c", "copy", "-movflags", "+faststart+disable_chpl", chaptered]).GetAwaiter().GetResult();
        void Require(bool value, string message) { if (!value) throw new Exception(message); }
        string[] Chapters(string path) {
            using var json = JsonDocument.Parse(engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_chapters", "-of", "json", path]).GetAwaiter().GetResult());
            return json.RootElement.GetProperty("chapters").EnumerateArray().Select(item => item.GetProperty("tags").GetProperty("title").GetString()!).ToArray();
        }
        test("final_audit_legacy_two_pass_preserves_chapter_titles", () => {
            var media = engine.ProbeAsync(chaptered).GetAwaiter().GetResult();
            var result = engine.EncodeAsync(media, new(Path.Combine(folder, "two-pass"), TargetMegabytes: 1), null).GetAwaiter().GetResult();
            Require(Chapters(result).SequenceEqual(new[] { "Opening", "Second" }), "Two-pass export silently removed chapter titles");
        });
        test("final_audit_legacy_quality_does_not_emit_malformed_audio_title_atom", () => {
            var media = engine.ProbeAsync(source).GetAwaiter().GetResult();
            var result = engine.EncodeAsync(media, new(Path.Combine(folder, "quality")), null).GetAwaiter().GetResult();
            var start = new ProcessStartInfo(engine.Ffprobe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
            foreach (var argument in new[] { "-v", "warning", "-show_format", "-of", "json", result }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!; var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEnd(); process.WaitForExit(); _ = output.GetAwaiter().GetResult();
            Require(process.ExitCode == 0 && !errors.Contains("UDTA parsing failed", StringComparison.Ordinal), "Legacy MP4 still contains the malformed raw audio title atom: " + errors);
        });
        test("final_audit_remux_keeps_embedded_cover", () => {
            var image = Path.Combine(folder, "cover.png"); var covered = Path.Combine(folder, "covered.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "color=red:s=32x32", "-frames:v", "1", image]).GetAwaiter().GetResult();
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-map", "0", "-c", "copy", "-attach", image, "-metadata:s:t:0", "mimetype=image/png", "-metadata:s:t:0", "filename=cover.png", covered]).GetAwaiter().GetResult();
            var media = engine.ProbeAsync(covered).GetAwaiter().GetResult();
            var result = engine.EncodeAsync(media, new(Path.Combine(folder, "remux"), StreamCopy: true, Format: 1), null).GetAwaiter().GetResult();
            using var json = JsonDocument.Parse(engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_streams", "-show_data_hash", "sha256", "-of", "json", result]).GetAwaiter().GetResult());
            var cover = json.RootElement.GetProperty("streams").EnumerateArray().FirstOrDefault(item => item.TryGetProperty("disposition", out var flags) && flags.GetProperty("attached_pic").GetInt32() == 1);
            Require(cover.ValueKind != JsonValueKind.Undefined, "Remux silently dropped the attached cover");
            Require(cover.GetProperty("tags").GetProperty("filename").GetString() == "cover.png", "Remux renamed the cover");
            var copiedImage = Path.Combine(folder, "remux-cover.png");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", result, "-map", "0:" + cover.GetProperty("index").GetInt32(), "-c", "copy", "-frames:v", "1", "-f", "image2", "-update", "1", copiedImage]).GetAwaiter().GetResult();
            Require(File.ReadAllBytes(image).SequenceEqual(File.ReadAllBytes(copiedImage)), "Remux changed the original PNG bytes");
        });
        foreach (var mutation in new[] { "offset", "count" }) test("final_audit_mp4_rejects_invalid_" + mutation + "_table", () => {
            var bytes = File.ReadAllBytes(chaptered);
            var position = bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(mutation == "offset" ? "stco" : "stts"));
            Require(position > 0, "Fixture table missing");
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(position + (mutation == "offset" ? 12 : 8), 4), uint.MaxValue);
            var corrupt = Path.Combine(folder, "invalid-" + mutation + ".mp4"); File.WriteAllBytes(corrupt, bytes);
            try { Mp4Inspector.Validate(corrupt); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Structural validator accepted an invalid " + mutation + " table");
        });
        test("final_audit_remux_rejects_unsupported_data_instead_of_silently_dropping_it", () => {
            var data = Path.Combine(folder, "telemetry.bin"); var transport = Path.Combine(folder, "telemetry.ts"); File.WriteAllText(data, "OWNED TELEMETRY FIXTURE");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-f", "data", "-i", data, "-map", "0", "-map", "1:0", "-c", "copy", transport]).GetAwaiter().GetResult();
            var media = engine.ProbeAsync(transport).GetAwaiter().GetResult(); var output = Path.Combine(folder, "telemetry-remux");
            try { engine.EncodeAsync(media, new(output, StreamCopy: true, Format: 1), null).GetAwaiter().GetResult(); }
            catch (InvalidOperationException error) when (error.Message.Contains("служебный поток", StringComparison.Ordinal)) {
                Require(!Directory.EnumerateFileSystemEntries(output).Any(), "Unsupported data rejection left output/staging"); return;
            }
            throw new Exception("Remux silently removed a private data stream");
        });
        test("final_audit_direct_conversion_cannot_overwrite_late_existing_result", () => {
            var output = Path.Combine(folder, "direct"); var sentinel = Path.Combine(output, "source_converted.mkv"); var injected = false;
            var context = new ProcessingContext(tools, Path.Combine(folder, "state"), Path.Combine(folder, "downloads"));
            var result = new ConversionService(context).ConvertAsync([new() { SourcePath = source, Name = "source.mkv", DurationSeconds = 4, FileSizeBytes = new FileInfo(source).Length }],
                new() { OutputFormat = "MKV", Quality = 28, CpuThreadCount = 2, UseGpuAcceleration = false, EnablePerformanceAutopilot = false, EnableSmartRemux = false }, output,
                new InlineProgress<ConversionProgress>(progress => { if (!injected && progress.Stage == "Preparing") { injected = true; File.WriteAllText(sentinel, "EXISTING RESULT MUST SURVIVE"); } }), CancellationToken.None).GetAwaiter().GetResult().Single();
            Require(injected && File.ReadAllText(sentinel) == "EXISTING RESULT MUST SURVIVE" && result.OutputPath != sentinel && File.Exists(result.OutputPath), "Direct ConversionService overwrote an existing result created after planning");
        });
        test("final_audit_direct_smart_remux_keeps_all_audio_tracks", () => {
            var context = new ProcessingContext(tools, Path.Combine(folder, "smart-state"), Path.Combine(folder, "smart-downloads"));
            var result = new ConversionService(context).ConvertAsync([new() { SourcePath = source, Name = "smart.mkv", DurationSeconds = 4, FileSizeBytes = new FileInfo(source).Length }],
                new() { OutputFormat = "MKV", AudioTracks = 2, UseGpuAcceleration = false, EnablePerformanceAutopilot = false, EnableSmartRemux = true }, Path.Combine(folder, "smart-export"), null, CancellationToken.None).GetAwaiter().GetResult().Single();
            Require(result.WasRemuxed && engine.ProbeAsync(result.OutputPath).GetAwaiter().GetResult().AudioTracks == 2, "Smart Remux dropped every audio track except the first");
        });
        test("final_audit_download_does_not_delete_unowned_old_folder", () => {
            var output = Path.Combine(folder, "downloads-safe"); var old = Path.Combine(output, ".nexa-download-unrelated"); Directory.CreateDirectory(old);
            var sentinel = Path.Combine(old, "keep.txt"); File.WriteAllText(sentinel, "KEEP"); Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
            var service = new ProcessingContext(tools, Path.Combine(folder, "download-state"), output).Downloader;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try { service.DownloadAsync("http://127.0.0.1:1/audit", "720p", null, timeout.Token).GetAwaiter().GetResult(); }
            catch (Exception error) when (error is OperationCanceledException or InvalidOperationException) { }
            Require(File.Exists(sentinel) && File.ReadAllText(sentinel) == "KEEP", "Downloader deleted an unowned old directory by prefix alone");
        });
        test("final_audit_cancel_does_not_claim_unstarted_foreign_file_as_partial", () => {
            var output = Path.Combine(folder, "cancel-ownership"); var sentinel = Path.Combine(output, "pending_converted.mkv"); var injected = false;
            var context = new ProcessingContext(tools, Path.Combine(folder, "cancel-state"), Path.Combine(folder, "unused-cancel-downloads"));
            using var cancellation = new CancellationTokenSource();
            try {
                new ConversionService(context).ConvertAsync([
                    new() { SourcePath = source, Name = "first.mkv", DurationSeconds = 4, FileSizeBytes = new FileInfo(source).Length },
                    new() { SourcePath = source, Name = "pending.mkv", DurationSeconds = 3, FileSizeBytes = new FileInfo(source).Length }],
                    new() { OutputFormat = "MKV", Quality = 28, CpuThreadCount = 2, ParallelJobs = 1, UseGpuAcceleration = false, EnablePerformanceAutopilot = false, EnableSmartRemux = false }, output,
                    new InlineProgress<ConversionProgress>(progress => { if (!injected && progress.Stage == "Preparing") { injected = true; File.WriteAllText(sentinel, "UNOWNED"); cancellation.Cancel(); } }), cancellation.Token).GetAwaiter().GetResult();
            } catch (ConversionBatchCanceledException error) {
                Require(injected && File.ReadAllText(sentinel) == "UNOWNED" && !error.IncompleteOutputPaths.Contains(sentinel), "Unstarted foreign file was reported as a recoverable partial"); return;
            }
            throw new Exception("Expected owned cancellation was not observed");
        });
        test("final_audit_direct_mp4_requires_structural_check_before_publication", () => {
            var output = Path.Combine(folder, "direct-invalid-mp4"); var tampered = false;
            var context = new ProcessingContext(tools, Path.Combine(folder, "invalid-mp4-state"), Path.Combine(folder, "unused-downloads"));
            try {
                new ConversionService(context).ConvertAsync([new() { SourcePath = source, Name = "source.mkv", DurationSeconds = 4, FileSizeBytes = new FileInfo(source).Length }],
                    new() { OutputFormat = "MP4", Quality = 28, CpuThreadCount = 2, UseGpuAcceleration = false, EnablePerformanceAutopilot = false, EnableSmartRemux = false }, output,
                    new InlineProgress<ConversionProgress>(progress => {
                        if (tampered || progress.Stage != "Verifying output") return;
                        var path = progress.OutputPath!; var bytes = File.ReadAllBytes(path); var position = bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes("stco"));
                        Require(position > 0, "Fixture has no chunk offsets");
                        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(position + 12, 4), uint.MaxValue);
                        File.WriteAllBytes(path, bytes); tampered = true; // Exclusively owned test output.
                    }), CancellationToken.None).GetAwaiter().GetResult();
            } catch (ConversionBatchFailedException) {
                Require(tampered && !Directory.EnumerateFiles(output, "*.mp4").Any(), "Unrelated failure or corrupt file publicly exposed"); return;
            }
            throw new Exception("Direct service published an MP4 with corrupt chunk offsets");
        });
        foreach (var kind in new[] { "future", "corrupt" }) test("final_audit_queue_save_preserves_" + kind + "_snapshot", () => {
            var path = Path.Combine(folder, kind + ".json"); var original = kind == "future" ? "{\"Schema\":9,\"Files\":[],\"FutureData\":\"KEEP\"}" : "{\"Schema\":1,\"Files\":[";
            File.WriteAllText(path, original); var store = new QueueStore(path);
            try { store.Save(new(1, new(folder), 1, [])); }
            catch (Exception error) when (error is IOException or InvalidOperationException or JsonException) { }
            Require(File.ReadAllText(path) == original, "Unreadable queue was silently overwritten instead of preserved");
        });
        test("final_audit_lossless_mp4_accepts_regenerated_chapter_track", () => {
            var service = new LosslessCutService(tools, new(2, ProcessPriorityClass.BelowNormal));
            var plan = service.AnalyzeAsync(chaptered, 1, 3, LosslessContainer.Mp4).GetAwaiter().GetResult();
            var result = service.ExportAsync(plan, Path.Combine(folder, "chapter-cut")).GetAwaiter().GetResult();
            Require(Chapters(result.Path).SequenceEqual(new[] { "Opening", "Second" }), "Lossless MP4 failed to preserve both intersecting chapter titles");
        });
        test("final_audit_autopilot_ignores_incomplete_cache_record", () => {
            var state = Path.Combine(folder, "cache-state"); Directory.CreateDirectory(state);
            File.WriteAllText(Path.Combine(state, "performance-profile.json"), "{\"Backend\":1,\"ParallelJobs\":2}");
            var service = new ProcessingContext(tools, state, Path.Combine(folder, "cache-downloads")).Autopilot;
            var loaded = typeof(PerformanceAutopilotService).GetMethod("LoadCachedPlan", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(service, null);
            Require(loaded == null, "Incomplete cache record reaches AnalyzeAsync with null identity strings");
        });
        test("final_audit_progress_failure_joins_its_owned_writer", () => {
            var hd = Path.Combine(folder, "writer-source.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=25:d=12", "-c:v", "libx264", "-preset", "ultrafast", "-threads", "2", hd]).GetAwaiter().GetResult();
            var context = new ProcessingContext(tools, Path.Combine(folder, "writer-state"), Path.Combine(folder, "writer-downloads"));
            var service = new ConversionService(context); Process? writer = null; var injected = false;
            try {
                try {
                    service.ConvertAsync([new() { SourcePath = hd, Name = "writer.mkv", DurationSeconds = 12, FileSizeBytes = new FileInfo(hd).Length }],
                        new() { OutputFormat = "MKV", Quality = 18, EncodingPreset = "Best quality", CpuThreadCount = 2, UseGpuAcceleration = false, EnablePerformanceAutopilot = false, EnableSmartRemux = false }, Path.Combine(folder, "writer-export"),
                        new InlineProgress<ConversionProgress>(progress => {
                            if (injected || progress.Stage != "Encoding with CPU") return;
                            foreach (var process in Process.GetProcessesByName("ffmpeg")) using (process) {
                                if (Parent(process) == Environment.ProcessId && string.Equals(process.MainModule?.FileName, engine.Ffmpeg, StringComparison.OrdinalIgnoreCase)) writer = Process.GetProcessById(process.Id);
                            }
                            Require(writer != null && !writer.HasExited, "No owned writer available for failure fixture");
                            service.PauseAll(); injected = true;
                            throw new IOException("Controlled progress callback failure");
                        }), CancellationToken.None).GetAwaiter().GetResult();
                } catch (ConversionBatchFailedException error) {
                    Require(injected && error.Message.Contains("Controlled progress callback failure", StringComparison.Ordinal), "Failed for an unrelated reason");
                }
                Require(injected && writer is { HasExited: true } && !service.HasActiveJobs, "Conversion returned while its suspended child writer was still alive");
            } finally {
                if (writer != null) { if (!writer.HasExited) { writer.Kill(true); writer.WaitForExit(); } writer.Dispose(); }
            }
        });
        test("final_audit_downloader_metadata_duration_handles_null_and_out_of_range", () => {
            // Mock the external yt-dlp boundary, never the production parser/service.
            var fakeTools = Path.Combine(folder, "metadata-tools"); Directory.CreateDirectory(fakeTools);
            // The fixture apphost is framework-dependent: a published hostfxr/hostpolicy
            // beside it would incorrectly redirect runtime discovery to this folder.
            foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll")
                .Where(path => Path.GetFileName(path) is not ("hostfxr.dll" or "hostpolicy.dll")))
                File.Copy(file, Path.Combine(fakeTools, Path.GetFileName(file)), false);
            foreach (var suffix in new[] { ".deps.json", ".runtimeconfig.json" }) File.Copy(Path.Combine(AppContext.BaseDirectory, "Apriconverter.Regressions" + suffix), Path.Combine(fakeTools, "Apriconverter.Regressions" + suffix), false);
            var host = Path.Combine(AppContext.BaseDirectory, "Apriconverter.Regressions.exe");
            if (!File.Exists(host)) host = Path.GetFullPath("tests/Apriconverter.Regressions/bin/Release/net10.0/Apriconverter.Regressions.exe");
            File.Copy(host, Path.Combine(fakeTools, "yt-dlp.exe"), false);
            File.WriteAllText(Path.Combine(fakeTools, "ffmpeg.exe"), "Unused fixture dependency");
            File.WriteAllText(Path.Combine(fakeTools, "deno.exe"), "Unused fixture dependency");
            var previous = Environment.GetEnvironmentVariable("APRI_AUDIT_METADATA_FIXTURE");
            var previousRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            try {
                if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase)) Environment.SetEnvironmentVariable("DOTNET_ROOT", Path.GetDirectoryName(Environment.ProcessPath));
                foreach (var value in new[] { "null", "\"unknown\"", "1e300", "-1", "12.5" }) {
                    Environment.SetEnvironmentVariable("APRI_AUDIT_METADATA_FIXTURE", "{\"title\":\"Fixture\",\"duration\":" + value + "}");
                    var service = new ProcessingContext(fakeTools, Path.Combine(folder, "metadata-state"), Path.Combine(folder, "metadata-downloads")).Downloader;
                    var info = service.AnalyzeAsync("https://example.invalid/fixture", CancellationToken.None).GetAwaiter().GetResult();
                    Require(info.Duration.TotalSeconds == (value == "12.5" ? 12.5 : 0), "Unexpected handling of downloader duration: " + value);
                }
            } finally {
                Environment.SetEnvironmentVariable("APRI_AUDIT_METADATA_FIXTURE", previous);
                Environment.SetEnvironmentVariable("DOTNET_ROOT", previousRoot);
            }
        });
    }

    [StructLayout(LayoutKind.Sequential)] private struct BasicInfo { public nint Reserved, Peb, Reserved2, Reserved3, Pid, ParentPid; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int infoClass, ref BasicInfo info, int length, out int returned);
    private static long Parent(Process process)
    {
        try { var info = new BasicInfo(); return NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<BasicInfo>(), out _) == 0 ? info.ParentPid.ToInt64() : -1; }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { return -1; }
    }
}
