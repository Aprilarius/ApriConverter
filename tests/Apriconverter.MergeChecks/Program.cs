using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

var tools = Path.GetFullPath(args[0]); var root = Path.GetFullPath(args[1]); Directory.CreateDirectory(root);
var legacy = new MediaEngine(tools);
var context = new ProcessingContext(tools, Path.Combine(root, "data"), Path.Combine(root, "downloads"));
var engine = new UnifiedMediaEngine(context);
var checks = new List<string>();
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks.Add(name); Console.WriteLine("PASS " + name); }
var source = Path.Combine(root, "Тест & merge ; исходник.mkv");
await legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=25:duration=3", "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-f", "lavfi", "-i", "sine=frequency=880:duration=3", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "pcm_s16le", source]);
var media = await legacy.ProbeAsync(source); Check(media.AudioTracks == 2, "Fixture has two audio tracks");
foreach (var preset in new[] { "Best quality", "Maximum speed" }) {
    var result = await engine.EncodeAsync(media, new(root, Quality: 27, Preset: preset), null, default);
    Check((await legacy.ProbeAsync(result)).VideoCodec == "h264", $"Standard H264 honors {preset} pipeline and publishes verified MP4");
}
foreach (var format in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }) {
    var options = new EncodeOptions(root, Quality: 27, Start: format == 1 ? 0 : .4, End: format == 1 ? null : 2.4, StreamCopy: format == 1, Format: format, Preset: "Turbo");
    var result = await engine.EncodeAsync(media, options, null, default);
    Check(File.Exists(result) && new FileInfo(result).Length > 0, $"Format {format} publishes a real file");
    var probed = await legacy.ProbeAsync(result);
    Check(Math.Abs(probed.Duration - (format == 1 ? 3 : 2)) < .25, $"Format {format} preserves requested duration");
    if (format < 7) Check(probed.AudioTracks == 2, $"Format {format} retains both audio tracks");
    else Check(probed.IsAudioOnly, $"Format {format} produces audio without video");
    if (format is 2 or 3) Check(probed.VideoCodec == (format == 2 ? "hevc" : "av1"), $"Format {format} uses the requested codec");
}
var audioSource = Path.Combine(root, "audio-only.wav");
var fallbackObserved = false;
var fallback = await engine.EncodeAsync(media, new(root, Encoder: "h264_nonexistent"), new InlineProgress<EncodeProgress>(p => fallbackObserved |= p.Detail.Contains("повторяем на CPU", StringComparison.Ordinal)), default);
Check(fallbackObserved && (await legacy.ProbeAsync(fallback)).VideoCodec == "h264", "Unavailable legacy GPU encoder falls back to verified CPU output");
await legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-nostdin", "-y", "-i", source, "-map", "0:a:0", "-c:a", "pcm_s16le", audioSource]);
var audioInfo = await legacy.ProbeAsync(audioSource);
var audioResult = await engine.EncodeAsync(audioInfo, new(root, Format: 7), null, default);
Check((await legacy.ProbeAsync(audioResult)).IsAudioOnly, "Audio input converts to MP3");
try { await engine.EncodeAsync(audioInfo, new(root, Format: 2), null, default); throw new Exception("Expected rejection"); } catch (ArgumentException) { Check(true, "Audio-to-video rejected before encoding"); }
var target = await engine.EncodeAsync(media, new(root, TargetMegabytes: 1, Format: 2, Preset: "Turbo"), null, default);
Check(new FileInfo(target).Length < 1_200_000, "HEVC target does not exceed budget by more than container allowance");
var same = new EncodeOptions(root, Format: 5, Preset: "Turbo");
var collision = await Task.WhenAll(engine.EncodeAsync(media, same, null, default), engine.EncodeAsync(media, same, null, default));
Check(collision[0] != collision[1] && collision.All(File.Exists), "Concurrent identical names publish distinct intact files");
var legacyCollision = await Task.WhenAll(engine.EncodeAsync(media, new(root), null, default), engine.EncodeAsync(media, new(root), null, default));
Check(legacyCollision[0] != legacyCollision[1] && legacyCollision.All(File.Exists), "Legacy concurrent publication retries name collisions");
engine.Pause();
var pausedJob = engine.EncodeAsync(media, new(root), null, default);
await Task.Delay(350);
Check(!pausedJob.IsCompleted, "Paused coordinator suspends a newly started legacy encoder");
engine.Resume(); Check(File.Exists(await pausedJob.WaitAsync(TimeSpan.FromSeconds(20))), "Resuming completes the suspended legacy encoder");
engine.Pause();
var pausedExtended = engine.EncodeAsync(media, new(root, Format: 2), null, default);
await Task.Delay(350); Check(!pausedExtended.IsCompleted, "Paused coordinator suspends a new Nexa pipeline");
engine.Resume(); Check(File.Exists(await pausedExtended.WaitAsync(TimeSpan.FromSeconds(20))), "Resuming completes the suspended Nexa pipeline");
Check(!Directory.EnumerateDirectories(root, ".apri-job-*").Any(), "Successful jobs remove owned staging directories");
using (var cancelled = new CancellationTokenSource()) {
    cancelled.Cancel();
    try { await engine.EncodeAsync(media, new(root, Format: 2), null, cancelled.Token); throw new Exception("Expected cancellation"); }
    catch (OperationCanceledException) { Check(!Directory.EnumerateDirectories(root, ".apri-job-*").Any(), "Cancellation cleans staging"); }
}
var queue = new QueueStore(Path.Combine(root, "state", "queue.json"));
var snapshot = new SavedQueue(1, same, 3, [new(source, collision[0], same, new(root, Format: 3))]); queue.Save(snapshot);
var restored = queue.Load(); Check(restored is { ParallelJobs: 3 } && restored.Files[0].Profile?.Format == 3 && restored.Files[0].ResultPath == collision[0], "Queue roundtrip retains global, per-file, completed settings");
File.WriteAllText(Path.Combine(root, "state", "queue.json"), "{broken"); Check(queue.Load() == null, "Corrupt snapshot does not crash startup");
File.WriteAllText(Path.Combine(root, "state", "queue.json"), "{\"Schema\":1,\"Defaults\":null,\"Files\":null}"); Check(queue.Load() == null, "Schema-shaped snapshot with null members is rejected");
var nexa = Path.Combine(root, "nexa-queue.json");
File.WriteAllText(nexa, JsonSerializer.Serialize(new { Files = new[] { new { SourcePath = source, CompletedOutputPath = collision[0] } } }));
Check(QueueStore.ReadNexa(nexa, root)?.Files[0].SourcePath == source, "Imports NexaConvert queue schema");
Check(!MediaDownloaderService.IsSupportedUrl("file:///C:/Windows/win.ini") && !MediaDownloaderService.IsSupportedUrl("https://user:pass@example.com/video") && MediaDownloaderService.IsSupportedUrl("https://example.com/video"), "Downloader validates protocol and credentials");
if (context.Downloader.IsAvailable) {
    var direct = await engine.EncodeAsync(media, new(root), null, default);
    var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    using var serveCancellation = new CancellationTokenSource();
    var server = Task.Run(async () => {
        while (!serveCancellation.IsCancellationRequested) {
            try {
                using var client = await listener.AcceptTcpClientAsync(serveCancellation.Token);
                await using var stream = client.GetStream(); using var reader = new StreamReader(stream, leaveOpen: true);
                var first = await reader.ReadLineAsync(); while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                var bytes = await File.ReadAllBytesAsync(direct);
                var header = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header);
                if (first?.StartsWith("HEAD ", StringComparison.Ordinal) != true) await stream.WriteAsync(bytes);
            } catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { break; }
        }
    });
    try {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var download = await context.Downloader.DownloadAsync($"http://127.0.0.1:{port}/video.mp4", "Best", null, timeout.Token);
        Check(File.ReadAllBytes(direct).SequenceEqual(File.ReadAllBytes(download.OutputPath)), "Real yt-dlp download against loopback preserves bytes");
        Check(!Directory.EnumerateDirectories(context.DownloadDirectory, ".nexa-download-*").Any(), "Downloader removes its own staging");
    } finally { serveCancellation.Cancel(); listener.Stop(); await server; }
}
var hlgSource = Path.Combine(root, "hlg-hdr.mp4");
await legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=2,setparams=color_primaries=bt2020:colorspace=bt2020nc:color_trc=arib-std-b67:range=tv", "-f", "lavfi", "-i", "sine=duration=2", "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le", "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc", "-color_range", "tv", "-c:a", "aac", hlgSource]);
var hlgMedia = await legacy.ProbeAsync(hlgSource);
Check(hlgMedia.IsHdr && hlgMedia.ColorTransfer == "arib-std-b67", "HLG HDR source is detected cleanly");
var hlgSdr = await engine.EncodeAsync(hlgMedia, new(root, Quality: 28, Format: 2, Preset: "Turbo", Resolution: "1280 × 720", ToneMapHdr: true), null, default);
var hlgProbed = await legacy.ProbeAsync(hlgSdr);
Check(!hlgProbed.IsHdr && hlgProbed.ColorTransfer == "bt709" && hlgProbed.VideoCodec == "hevc", "Extended HEVC pipeline tone-maps HLG HDR to verified BT.709 SDR");
var gpuEncoders = await legacy.DetectEncodersAsync();
var gpuOrAuto = gpuEncoders.FirstOrDefault(e => e != "libx264") ?? "auto";
var gpuHdrSdr = await engine.EncodeAsync(hlgMedia, new(root, Encoder: gpuOrAuto, TargetMegabytes: 1, Format: 0, Preset: "Maximum speed", ToneMapHdr: true), null, default);
var gpuProbed = await legacy.ProbeAsync(gpuHdrSdr);
Check(!gpuProbed.IsHdr && gpuProbed.ColorTransfer == "bt709", "Target-size pipeline tone-maps HDR to BT.709 SDR without zero-copy conflicts");
try {
    await engine.EncodeAsync(hlgMedia with { IsHdr = true, IsDolbyVisionProfile5 = true }, new(root, ToneMapHdr: true), null, default);
    throw new Exception("Dolby Vision Profile 5 should require stream copy");
} catch (InvalidOperationException error) when (error.Message.Contains("Dolby Vision", StringComparison.Ordinal)) {
    Check(true, "Dolby Vision Profile 5 rejects unsupported SDR tone mapping cleanly");
}
File.WriteAllText(Path.Combine(root, "merge-results.json"), JsonSerializer.Serialize(new { passed = checks.Count, checks }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"PASSED {checks.Count}");
