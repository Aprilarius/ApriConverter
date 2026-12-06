using System.Collections.Concurrent;
using Apriconverter.Core.Processing;

namespace Apriconverter.Core;

/// <summary>ApriConverter validation and safe publication around NexaConvert's codec pipelines.</summary>
public sealed class UnifiedMediaEngine(ProcessingContext context, SubtitleRenderContext? subtitleRender = null)
{
    private readonly ProcessSupervisor supervisor = new();
    private readonly MediaEngine legacy = new(context.ToolsDirectory);
    private readonly ConcurrentDictionary<ConversionService, byte> active = new();
    private readonly object pauseLock = new();
    private bool paused;
    public void Pause() { lock (pauseLock) { paused = true; supervisor.Pause(); foreach (var service in active.Keys) service.PauseAll(); } }
    public void Resume() { lock (pauseLock) { paused = false; supervisor.Resume(); foreach (var service in active.Keys) service.ResumeAll(); } }
    public static readonly string[] Formats = ["MP4 · H.264", "MKV · без перекодирования", "MP4 · HEVC", "MP4 · AV1", "MKV · H.264", "MOV · H.264", "AVI · H.264", "MP3 · аудио", "AAC · аудио", "WAV · аудио", "FLAC · аудио", "GIF · анимация", "WebP · анимация"];
    public static bool IsAudioFormat(int format) => format is >= 7 and <= 10;
    public static bool IsAnimatedFormat(int format) => format is 11 or 12;

    public async Task<string> EncodeAsync(MediaInfo media, EncodeOptions options, IProgress<EncodeProgress>? progress, CancellationToken token, EncodingResources? resources = null)
    {
        if (!EncodeRules.AreValidOptions(options)) throw new ArgumentException("Некорректные настройки экспорта.", nameof(options));
        using var audioSourceLock = !options.StreamCopy && options.AudioLanguages != null ? new FileStream(media.Path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        if (!options.StreamCopy && options.AudioLanguages != null) { media = await legacy.ProbeAsync(media.Path, token); options = EncodeRules.ResolveAudioOptions(media, options); }
        if(subtitleRender!=null) { if(options.StreamCopy || options.PreserveHdr10 || options.Format==1 || IsAudioFormat(options.Format))throw new ArgumentException("Наложение субтитров требует перекодирования в SDR."); options=options with {Encoder="libx264"}; }
        EncodeRules.EnsureAudioAllowed(media, options);
        resources = (resources ?? EncodingResources.Default).Normalize();
        var automaticDevice = options.Encoder == "auto";
        if (options.Encoder == "auto") {
            var backend = context.Hardware.Recommended?.Backend;
            options = options with { Encoder = backend switch { HardwareEncoderBackend.AmdAmf => "h264_amf", HardwareEncoderBackend.NvidiaNvenc => "h264_nvenc", HardwareEncoderBackend.IntelQuickSync => "h264_qsv", _ => "libx264" } };
        }
        var advanced = EncodeRules.UsesExtendedPipeline(options);
        if (options.StreamCopy || !advanced)
        {
            if (media.IsAudioOnly) throw new ArgumentException("Для аудиофайла выберите MP3, AAC, WAV или FLAC.");
            try { return await new MediaEngine(context.ToolsDirectory, supervisor, resources, subtitleRender).EncodeAsync(media, options, progress, token); }
            catch (InvalidOperationException) when (!options.StreamCopy && options.Encoder != "libx264" && !token.IsCancellationRequested) {
                progress?.Report(new EncodeProgress(0, "GPU недоступен или не прошёл проверку; повторяем на CPU"));
                return await new MediaEngine(context.ToolsDirectory, supervisor, resources, subtitleRender).EncodeAsync(media, options with { Encoder = "libx264" }, progress, token);
            }
        }
        var audio = IsAudioFormat(options.Format);
        var animated = IsAnimatedFormat(options.Format);
        if (media.IsAudioOnly && !audio) throw new ArgumentException("Аудио нельзя конвертировать в видео. Выберите аудиоформат.");
        if (audio && media.AudioTracks == 0) throw new ArgumentException("В исходнике нет аудиодорожки.");
        EncodeRules.EnsureHdrAllowed(media, options);
        var toneMapHdr = EncodeRules.ShouldToneMapHdr(media, options);
        if (!audio && !animated && media.SubtitleTracks > 0 && !options.DropSubtitles) throw new ArgumentException("Перекодирование удалит субтитры. Подтвердите это или выберите MKV без перекодирования.");
        var duration = EncodeRules.Duration(media, options);
        var fullDuration = EncodeRules.Duration(media, options with { Sample = false });
        if (animated && duration > 60) throw new ArgumentException("Для GIF/WebP выберите фрагмент длительностью до 60 секунд.");
        if (!audio && !animated && options.TargetMegabytes is int size) EncodeRules.TargetVideoBitrate(size, fullDuration, EncodeRules.OutputAudioTracks(media, options), EncodeRules.AudioBitrate(options));
        var folder = Path.GetFullPath(options.OutputFolder);
        Directory.CreateDirectory(folder);
        // FFmpeg may overwrite only our exclusively owned staging directory.
        var stage = Path.Combine(folder, ".apri-job-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var service = new ConversionService(context);
        lock (pauseLock) { active.TryAdd(service, 0); if (paused) service.PauseAll(); }
        try
        {
            var format = options.Format switch { 2 or 3 => "MP4", 4 => "MKV", 5 => "MOV", 6 => "AVI", 7 => "MP3", 8 => "AAC", 9 => "WAV", 10 => "FLAC", 11 => "GIF", 12 => "WEBP", _ => "MP4" };
            ConversionSettings BuildSettings(bool allowGpu) => new() {
                OutputFormat = format, Codec = options.Format switch { 2 => "H.265 (HEVC)", 3 => "AV1", _ => "H.264 (AVC)" },
                Quality = !audio && (animated || options.TargetMegabytes == null) ? options.Quality : null,
                TargetBytes = !animated && options.TargetMegabytes is int mb ? Math.Max(1, (long)(mb * 1_000_000d * duration / fullDuration)) : null,
                AudioTracks = animated ? 0 : EncodeRules.OutputAudioTracks(media, options), AudioTrack = animated ? null : options.AudioTrack, MuteAudio = animated || options.MuteAudio,
                PrimaryAudioTrack = animated ? null : options.PrimaryAudioTrack, AudioSelection = animated ? null : options.AudioSelection, AudioBitrateKbps = animated ? null : options.AudioBitrateKbps, AudioChannels = animated ? null : options.AudioChannels, AudioMetadata = animated ? [] : media.AudioStreams,
                TrimStart = options.Start, TrimDuration = duration,
                Resolution = options.Resolution, FrameRate = options.FrameRate, EncodingPreset = options.Preset,
                UseGpuAcceleration = allowGpu && !options.PreserveHdr10 && !animated && options.Encoder != "libx264",
                HardwareEncoder = !allowGpu ? "CPU only" : automaticDevice ? "Auto" : options.Encoder.Contains("amf") ? "AMD" : options.Encoder.Contains("nvenc") ? "NVIDIA" : options.Encoder.Contains("qsv") ? "Intel" : "CPU only",
                EnableSmartRemux = false, EnableLivePreview = false, VerifyOutput = !animated, EnablePerformanceAutopilot = !animated && !options.PreserveHdr10 && options.Autopilot,
                PreserveIncompleteOutputs = false,
                ValidateBeforePublication = false,
                CpuThreadCount = resources.Threads, ProcessPriority = resources.Priority, ParallelJobs = 1,
                ToneMapHdr = toneMapHdr, SubtitleRender = subtitleRender,
                PreserveHdr10 = options.PreserveHdr10, Hdr10 = media.Hdr10,
                SourceColorTransfer = media.ColorTransfer,
                SourceColorPrimaries = media.ColorPrimaries,
                SourceColorSpace = media.ColorSpace,
                SourceColorRange = media.ColorRange
            };
            var settings = BuildSettings(allowGpu: true);
            var file = new MediaFileItem { SourcePath = media.Path, Name = media.Name, FileSizeBytes = media.Bytes, DurationSeconds = duration };
            var updates = new InlineProgress<ConversionProgress>(p => progress?.Report(new EncodeProgress(p.FilePercent, $"{p.Stage} · {p.Encoder} · {p.Speed}")));
            var results = await service.ConvertAsync([file], settings, stage, updates, token);
            var result = results.Single().OutputPath;
            if (animated) {
                if (!File.Exists(result) || new FileInfo(result).Length == 0) throw new InvalidOperationException("Не удалось создать анимацию.");
            } else {
                var audioVerified = await legacy.ProbeAsync(result, token);
                EncodeRules.EnsureOutputAudioAllowed(media, options, audioVerified);
                if (options.PreserveHdr10 && settings.UseGpuAcceleration) {
                    try { Hdr10Policy.EnsureOutput(media, options, audioVerified); }
                    catch (InvalidOperationException) when (!token.IsCancellationRequested) {
                        try { File.Delete(result); } catch (IOException) { }
                        progress?.Report(new EncodeProgress(0, "GPU не сохранил метаданные HDR10; повторяем на CPU"));
                        results = await service.ConvertAsync([file], BuildSettings(allowGpu: false), stage, updates, token);
                        result = results.Single().OutputPath;
                        audioVerified = await legacy.ProbeAsync(result, token);
                        EncodeRules.EnsureOutputAudioAllowed(media, options, audioVerified);
                        Hdr10Policy.EnsureOutput(media, options, audioVerified);
                    }
                } else {
                    Hdr10Policy.EnsureOutput(media, options, audioVerified);
                }
                if (format is "MP4" or "MOV") await legacy.ValidateMp4Async(result, duration, token, Math.Max(0, media.VideoStart - options.Start), requireH264: options.Format != 2 && options.Format != 3);
                else if (!audio) {
                    var info = await legacy.ProbeAsync(result, token);
                    if (Math.Abs(info.Duration - duration) > Math.Max(.5, duration * .02)) throw new InvalidOperationException("Длительность результата не совпадает с заданием.");
                }
            }
            token.ThrowIfCancellationRequested();
            for (var suffix = 0; ; suffix++) {
                var label = (options.Sample ? "_sample" : "_apri") + (suffix == 0 ? "" : $"_{suffix}");
                var destination = OutputNames.Combine(folder, Path.GetFileNameWithoutExtension(media.Path), label, Path.GetExtension(result));
                try { File.Move(result, destination, false); progress?.Report(new EncodeProgress(100, "Готово")); return destination; }
                catch (IOException) when (File.Exists(destination)) { }
            }
        }
        finally {
            active.TryRemove(service, out _); service.ResumeAll();
            try {
                foreach (var path in Directory.EnumerateFiles(stage)) {
                    try { File.Delete(path); context.Recovery.Complete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                Directory.Delete(stage, false);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

public sealed class InlineProgress<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }
