using System.Security.Cryptography;
using System.Text.Json;
using Apriconverter.Core;

var tools = Path.GetFullPath(args[0]);
var folder = Path.GetFullPath(args[1]);
Directory.CreateDirectory(folder);
var engine = new MediaEngine(tools);
var passed = new List<string>();
void Check(bool value, string message) { if (!value) throw new Exception(message); }
void Pass(string name) { passed.Add(name); Console.WriteLine("PASS " + name); }
var source = Path.Combine(folder, "Тест & исходник ;.mkv");
await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=18",
    "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=18", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "18", "-c:a", "pcm_s16le", "-shortest", source]);
var originalHash = SHA256.HashData(await File.ReadAllBytesAsync(source));
var info = await engine.ProbeAsync(source);
Check(info.Width == 640 && info.Height == 360 && Math.Abs(info.Duration - 18) < .1 && info.AudioTracks == 1, "Probe must report real media metadata");
Pass("probe_cyrillic_and_shell_characters");
var progressValues = new List<double>();
var progress = new InlineProgress(p => progressValues.Add(p.Percent));
var output = await engine.EncodeAsync(info, new EncodeOptions(folder, Start: 2, End: 6), progress);
var result = await engine.ProbeAsync(output);
Check(result.VideoCodec == "h264" && result.Width == 640 && result.Height == 360 && Math.Abs(result.Duration - 4) < .15 && result.AudioTracks == 1, "Exact trim must produce a 4-second playable H.264 file with audio");
Check(progressValues.Count > 0 && progressValues[^1] == 100, "Progress must complete");
Pass("convert_and_exact_trim_real_file");
var second = await engine.EncodeAsync(info, new EncodeOptions(folder, Start: 2, End: 6), null);
Check(second != output && File.Exists(output), "Existing output must not be overwritten");
Pass("output_collision_preserves_previous_result");
var copied = await engine.EncodeAsync(info, new EncodeOptions(folder, StreamCopy: true), null);
var sourceVideo = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-i", source, "-map", "0:v:0", "-c", "copy", "-f", "hash", "-hash", "sha256", "-"]);
var copiedVideo = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-i", copied, "-map", "0:v:0", "-c", "copy", "-f", "hash", "-hash", "sha256", "-"]);
Check(sourceVideo == copiedVideo, "Remux must preserve encoded video packets");
Pass("mkv_remux_preserves_video_bitstream");
var compressed = await engine.EncodeAsync(info, new EncodeOptions(folder, TargetMegabytes: 2), null);
var size = new FileInfo(compressed).Length;
Check(size > 1_700_000 && size < 2_150_000, $"Two-pass output should be close to 2 MB, actual {size}");
Pass("two_pass_target_size");
var sample = await engine.EncodeAsync(info, new EncodeOptions(folder, Sample: true), null);
Check(Math.Abs((await engine.ProbeAsync(sample)).Duration - 15) < .15, "Sample must be limited to 15 seconds");
Pass("sample_is_real_fifteen_second_encode");
using (var cts = new CancellationTokenSource())
{
    var sawEncodedProgress = false;
    var cancelProgress = new InlineProgress(p => { if (p.Percent > 0 && p.Percent < 100) { sawEncodedProgress = true; cts.Cancel(); } });
    try { await engine.EncodeAsync(info, new EncodeOptions(Path.Combine(folder, "cancelled")), cancelProgress, cts.Token); throw new Exception("Cancellation was ignored"); }
    catch (OperationCanceledException) { }
    Check(sawEncodedProgress, "Cancellation must happen after encoded progress, not before process startup");
}
Check(!Directory.EnumerateFiles(Path.Combine(folder, "cancelled")).Any(), "Cancellation must not leave partial outputs");
Pass("cancel_cleans_partial_result");
try { await engine.EncodeAsync(info with { IsHdr = true }, new EncodeOptions(folder), null); throw new Exception("HDR was silently changed"); }
catch (InvalidOperationException error) when (error.Message.Contains("HDR")) { }
Pass("hdr_is_not_silently_converted");
var hdrSource = Path.Combine(folder, "hdr-source.mp4");
await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=2,setparams=color_primaries=bt2020:colorspace=bt2020nc:color_trc=smpte2084:range=tv", "-f", "lavfi", "-i", "sine=duration=2", "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le", "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-color_range", "tv", "-c:a", "aac", hdrSource]);
var hdrInfo = await engine.ProbeAsync(hdrSource);
Check(hdrInfo.IsHdr && hdrInfo.ColorTransfer == "smpte2084" && hdrInfo.ColorPrimaries == "bt2020", "HDR10 fixture must probe as HDR");
var hdrSdr = await engine.EncodeAsync(hdrInfo, new EncodeOptions(folder, ToneMapHdr: true), null);
var hdrSdrInfo = await engine.ProbeAsync(hdrSdr);
Check(!hdrSdrInfo.IsHdr && hdrSdrInfo.ColorTransfer == "bt709" && hdrSdrInfo.ColorPrimaries == "bt709" && hdrSdrInfo.ColorSpace == "bt709" && Math.Abs(hdrSdrInfo.Duration - hdrInfo.Duration) < .15, "HDR to SDR tonemap must output verified BT.709 SDR");
Pass("hdr_to_sdr_tonemap_publishes_verified_bt709");
var hdrThumb = await engine.ThumbnailAsync(hdrInfo, folder);
Check(hdrThumb != null && File.Exists(hdrThumb), "HDR thumbnail should render cleanly with tone mapping");
Pass("hdr_thumbnail_tonemapped");
try { await engine.EncodeAsync(info with { SubtitleTracks = 1 }, new EncodeOptions(folder), null); throw new Exception("Subtitles were silently lost"); }
catch (InvalidOperationException error) when (error.Message.Contains("субтитры")) { }
Pass("subtitles_require_explicit_drop_consent");
var finalSourceHash = SHA256.HashData(await File.ReadAllBytesAsync(source));
Check(originalHash.SequenceEqual(finalSourceHash), "Source file must remain byte-identical");
Check(!Directory.EnumerateFiles(folder, ".apri-*").Any(), "Temporary files must be cleaned");
Pass("source_unchanged_and_temporary_files_cleaned");
var hardware = await engine.DetectEncodersAsync();
Console.WriteLine("Verified encoders: " + string.Join(", ", hardware));
foreach (var encoder in hardware.Where(name => name != "libx264"))
{
    var accelerated = await engine.EncodeAsync(info, new EncodeOptions(folder, Encoder: encoder, Start: 1, End: 3), null);
    var acceleratedInfo = await engine.ProbeAsync(accelerated);
    Check(acceleratedInfo.VideoCodec == "h264" && acceleratedInfo.AudioTracks == 1 && Math.Abs(acceleratedInfo.Duration - 2) < .15,
        "Detected GPU must encode real source frames with audio");
    Pass("actual_video_conversion_" + encoder);
}
await File.WriteAllTextAsync(Path.Combine(folder, "results.json"), JsonSerializer.Serialize(new { passed, hardware, targetBytes = size, sourceHash = Convert.ToHexString(originalHash) }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"COMPLETE: {passed.Count} checks passed");

sealed class InlineProgress(Action<EncodeProgress> report) : IProgress<EncodeProgress>
{
    public void Report(EncodeProgress value) => report(value);
}
