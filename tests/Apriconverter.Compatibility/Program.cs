using System.Globalization;
using System.Buffers.Binary;
using System.Text.Json;
using Apriconverter.Core;

var engine = new MediaEngine(Path.GetFullPath(args[0]));
var folder = Path.GetFullPath(args[1]); Directory.CreateDirectory(folder);
var fixture = Path.Combine(folder, "one-frame-long-audio.mkv");
await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "color=red:s=160x90:r=25:d=0.04",
    "-f", "lavfi", "-i", "sine=frequency=440:duration=12", "-c:v", "libx264", "-c:a", "aac", fixture]);
var media = await engine.ProbeAsync(fixture);
try
{
    var broken = await engine.EncodeAsync(media, new EncodeOptions(folder), null);
    var probe = await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-select_streams", "V:0", "-show_entries", "stream=duration,nb_frames", "-of", "json", broken]);
    using var json = JsonDocument.Parse(probe);
    var stream = json.RootElement.GetProperty("streams")[0];
    throw new Exception($"REGRESSION: accepted MP4 with video duration={stream.GetProperty("duration")}, frames={stream.GetProperty("nb_frames")}, container duration={(await engine.ProbeAsync(broken)).Duration}");
}
catch (InvalidOperationException error) when (error.Message.Contains("видеодорожк", StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine("PASS rejects_one_frame_video_masked_by_long_audio");
}
if (Directory.EnumerateFiles(folder,"one-frame-long-audio_apri*.mp4").Any() || Directory.EnumerateFiles(folder,".apri-*.mp4").Any())
    throw new Exception("Rejected video must not leave completed or partial MP4 outputs");
if (args.Contains("--regression-only")) return;

var results = new List<object>();
var encoders = await engine.DetectEncodersAsync();
string? validMp4 = null;
foreach (var scenario in new[] { "ordinary", "fractional-fps", "vfr", "offset-ts", "no-audio", "delayed-audio", "long-gop", "audio-outlasts-video", "portrait-odd", "video-only-source", "low-fps", "fragmented-input" })
{
    var input = Path.Combine(folder, scenario + (scenario == "offset-ts" ? ".ts" : scenario == "fragmented-input" ? ".mp4" : ".mkv"));
    var rate = scenario == "fractional-fps" ? "30000/1001" : scenario == "low-fps" ? "1" : "25";
    var dimensions = scenario == "portrait-odd" ? "181x321" : "320x180";
    var videoDuration = scenario == "long-gop" ? "22" : "8";
    var generation = new List<string> { "-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", $"testsrc=s={dimensions}:r={rate}:d={videoDuration}" };
    if (scenario is not ("no-audio" or "video-only-source"))
    {
        if (scenario == "delayed-audio") generation.AddRange(["-itsoffset", "0.4"]);
        var audioDuration = scenario == "long-gop" ? "22" : scenario == "audio-outlasts-video" ? "12" : "7.6";
        generation.AddRange(["-f", "lavfi", "-i", $"sine=frequency=880:sample_rate=48000:duration={audioDuration}"]);
    }
    if (scenario == "vfr") generation.AddRange(["-vf", @"select=not(mod(n\,3))+not(mod(n\,5))", "-fps_mode", "vfr"]);
    if (scenario == "offset-ts") generation.AddRange(["-output_ts_offset", "90"]);
    generation.AddRange(["-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv444p", "-c:a", "aac"]);
    if (scenario == "long-gop") generation.AddRange(["-g", "9999", "-sc_threshold", "0"]);
    if (scenario == "fragmented-input") generation.AddRange(["-movflags", "+frag_keyframe+empty_moov+default_base_moof", "-g", "50"]);
    generation.Add(input);
    await engine.RunToolAsync(engine.Ffmpeg, generation);
    var info = await engine.ProbeAsync(input);
    foreach (var encoder in encoders)
    {
        var destination = Path.Combine(folder, scenario + "-" + encoder);
        var options = new EncodeOptions(destination, Encoder: encoder);
        string output;
        try { output = await engine.EncodeAsync(info, options, null); }
        catch (InvalidOperationException error) when (scenario == "audio-outlasts-video" && error.Message.Contains("видеодорожк"))
        {
            Console.WriteLine("PASS rejects_audio_outlasts_video/" + encoder); results.Add(new { name = scenario + "/" + encoder, rejected = true }); continue;
        }
        if (scenario == "audio-outlasts-video") throw new Exception("Unexplained video/audio duration mismatch accepted");
        await AssertCompatibility(output, info.Duration, scenario + "/" + encoder);
        if (scenario == "ordinary" && encoder == "libx264") validMp4 = output;
    }
    if (scenario == "ordinary")
    {
        await AssertCompatibility(await engine.EncodeAsync(info, new EncodeOptions(Path.Combine(folder, "trim"), Start: 1.3, End: 6.7), null), 5.4, "fractional_trim");
        await AssertCompatibility(await engine.EncodeAsync(info, new EncodeOptions(Path.Combine(folder, "target"), TargetMegabytes: 1), null), info.Duration, "target_size_two_pass");
        await AssertCompatibility(await engine.EncodeAsync(info, new EncodeOptions(Path.Combine(folder, "sample"), Sample: true), null), info.Duration, "sample");
        var tiny = await engine.EncodeAsync(info, new EncodeOptions(Path.Combine(folder, "near-end-trim"), Start: 7.8, End: 8), null);
        var tinyInfo = await engine.ProbeAsync(tiny);
        if (tinyInfo.Duration <= 0 || tinyInfo.Duration > .4) throw new Exception("Near-end trim invalid");
        Console.WriteLine("PASS legitimate_subsecond_trim"); results.Add(new { name = "legitimate_subsecond_trim", duration = tinyInfo.Duration });
    }
}
if (validMp4 == null) throw new Exception("No reference MP4 generated");
await CheckCorruptHeaders(validMp4);
var covered = Path.Combine(folder,"with-cover.mp4");
await engine.RunToolAsync(engine.Ffmpeg, ["-v","error","-nostdin","-y","-i",Path.Combine(folder,"ordinary.mkv"),"-f","lavfi","-i","color=blue:s=400x400:r=25:d=0.04",
    "-map","1:v:0","-map","0:v:0","-map","0:a:0","-c:v:0","mjpeg","-disposition:v:0","attached_pic","-c:v:1","copy","-c:a","aac",covered]);
var coveredInfo = await engine.ProbeAsync(covered);
if (coveredInfo.Width != 320 || coveredInfo.Height != 180) throw new Exception("Cover selected instead of main video");
await AssertCompatibility(await engine.EncodeAsync(coveredInfo,new EncodeOptions(Path.Combine(folder,"cover-output")),null),coveredInfo.Duration,"cover_is_not_selected_as_video");
var raw = Path.Combine(folder, "missing-container-duration.h264");
await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-y", "-i", validMp4, "-map", "0:V:0", "-c", "copy", "-bsf:v", "h264_mp4toannexb", raw]);
try { await engine.ProbeAsync(raw); throw new Exception("Raw stream without duration accepted unexpectedly"); }
catch (InvalidOperationException error) when (error.Message.Contains("длительность"))
{ Console.WriteLine("PASS rejects_unavailable_input_duration"); results.Add(new { name = "rejects_unavailable_input_duration" }); }
await File.WriteAllTextAsync(Path.Combine(folder, "compatibility-results.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"COMPLETE: initial regression + {results.Count} compatibility checks");

async Task AssertCompatibility(string output, double expected, string name)
{
    var text = await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_format", "-show_streams", "-of", "json", output]);
    using var doc = JsonDocument.Parse(text);
    var video = doc.RootElement.GetProperty("streams").EnumerateArray().First(s => s.GetProperty("codec_type").GetString() == "video");
    var duration = double.Parse(video.GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
    if (duration <= 0 || Math.Abs(duration - expected) > .6) throw new Exception(name + ": bad video duration " + duration);
    if (video.GetProperty("codec_tag_string").GetString() != "avc1" || video.GetProperty("pix_fmt").GetString() != "yuv420p") throw new Exception(name + ": incompatible codec signalling");
    if (name.StartsWith("delayed-audio"))
    {
        var audio = doc.RootElement.GetProperty("streams").EnumerateArray().First(stream => stream.GetProperty("codec_type").GetString()=="audio");
        var audioStart = double.Parse(audio.GetProperty("start_time").GetString()!,CultureInfo.InvariantCulture);
        var videoStart = double.Parse(video.GetProperty("start_time").GetString()!,CultureInfo.InvariantCulture);
        if (Math.Abs((audioStart-videoStart)-.4)>.08) throw new Exception(name+": original A/V offset not preserved");
    }
    var keyText = await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-skip_frame", "nokey", "-select_streams", "V:0", "-show_entries", "frame=best_effort_timestamp_time", "-of", "json", output]);
    using var keyDocument = JsonDocument.Parse(keyText);
    var keys = keyDocument.RootElement.GetProperty("frames").EnumerateArray().Select(frame => double.Parse(frame.GetProperty("best_effort_timestamp_time").GetString()!, CultureInfo.InvariantCulture)).ToArray();
    if (keys.Length == 0 || keys[0] > .1 || keys.Zip(keys.Skip(1), (a,b) => b-a).Any(gap => gap > 2.2) || duration-keys[^1] > 2.2)
        throw new Exception(name + ": excessive interval between seek points");
    foreach (var fraction in new[] { .25, .5, .9 })
    {
        var frames = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-xerror", "-nostdin", "-noaccurate_seek", "-ss", EncodeRules.Number(duration * fraction), "-i", output,
            "-map", "0:V:0", "-frames:v", "1", "-an", "-f", "framemd5", "-"]);
        if (!frames.Split('\n').Any(line => line.Length > 0 && !line.StartsWith('#'))) throw new Exception(name + ": seek produced no frame at " + fraction);
    }
    results.Add(new { name, videoDuration = duration, expected, output });
    Console.WriteLine("PASS " + name + " · video=" + duration.ToString("0.###", CultureInfo.InvariantCulture) + "s · seeks=25/50/90%");
}

async Task CheckCorruptHeaders(string valid)
{
    var original = await File.ReadAllBytesAsync(valid);
    foreach (var kind in new[] { "mvhd-zero", "mdhd-zero", "empty-sync-index", "bad-chunk-offset", "truncated", "moov-at-end" })
    {
        var bytes = original.ToArray();
        int Find(string box) { var index = bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(box)); return index >= 4 ? index : throw new Exception("Fixture lacks " + box); }
        if (kind is "mvhd-zero" or "mdhd-zero")
        {
            var index = Find(kind.StartsWith("mvhd") ? "mvhd" : "mdhd");
            var v1 = bytes[index+4] == 1;
            bytes.AsSpan(index+4+(v1 ? 24 : 16),v1 ? 8 : 4).Clear();
        }
        else if (kind == "empty-sync-index") bytes.AsSpan(Find("stss")+8,4).Clear();
        else if (kind == "bad-chunk-offset") bytes.AsSpan(Find("stco")+12,4).Fill(255);
        else if (kind == "truncated") bytes = bytes[..(bytes.Length/2)];
        else
        {
            var moovStart = Find("moov")-4;
            var moovSize = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(moovStart,4));
            bytes = [..bytes[..moovStart],..bytes[(moovStart+moovSize)..],..bytes[moovStart..(moovStart+moovSize)]];
        }
        var path = Path.Combine(folder,"corrupt-"+kind+".mp4"); await File.WriteAllBytesAsync(path,bytes);
        try { await engine.ValidateMp4Async(path,8); throw new Exception("Accepted invalid MP4: "+kind); }
        catch (InvalidOperationException) { Console.WriteLine("PASS rejects_"+kind); results.Add(new { name="rejects_"+kind }); }
    }
}
