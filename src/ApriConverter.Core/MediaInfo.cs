using System.Globalization;

namespace Apriconverter.Core;

public sealed record AudioTrackInfo(int Index, string Codec, string Language, string Title, int Channels, string ChannelLayout) { public bool IsDefault { get; init; } }

public sealed record MediaInfo(string Path, double Duration, long Bytes, int Width, int Height,
    string VideoCodec, string FrameRate, int AudioTracks, int SubtitleTracks, bool IsHdr)
{
    public long SourceStamp { get; init; }
    public IReadOnlyList<AudioTrackInfo> AudioStreams { get; init; } = [];
    public double VideoStart { get; init; }
    public string ColorTransfer { get; init; } = "";
    public string ColorPrimaries { get; init; } = "";
    public string ColorSpace { get; init; } = "";
    public string ColorRange { get; init; } = "";
    public bool IsDolbyVisionProfile5 { get; init; }
    public bool HasDolbyVision { get; init; }
    public bool HasDynamicHdr { get; init; }
    public string PixelFormat { get; init; } = "";
    public Hdr10Metadata? Hdr10 { get; init; }
    public string HdrLabel => IsDolbyVisionProfile5 ? "Dolby Vision P5" : ColorTransfer == "arib-std-b67" ? "HDR · HLG" : IsHdr ? "HDR10" : "SDR";
    public string Name => System.IO.Path.GetFileName(Path);
    public string Size => FormatBytes(Bytes);
    public bool IsAudioOnly => Width == 0 && Height == 0;
    public string Summary => IsAudioOnly ? $"Аудио · {VideoCodec.ToUpperInvariant()}" : $"{Width} × {Height} · {VideoCodec.ToUpperInvariant()} · {FrameRate} fps";
    public string Length => FormatDuration(Duration);
    public static string FormatDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0 || seconds >= long.MaxValue) return "—";
        var total = (long)seconds;
        return total >= 3600 ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}" : $"{total / 60:00}:{total % 60:00}";
    }
    public static string FormatBytes(long bytes) => bytes >= 1_000_000_000
        ? $"{bytes / 1_000_000_000d:0.00} ГБ" : $"{bytes / 1_000_000d:0.0} МБ";
}

public sealed record EncodeOptions(string OutputFolder, string Encoder = "libx264", int Quality = 23,
    int? TargetMegabytes = null, double Start = 0, double? End = null, bool StreamCopy = false,
    bool DropSubtitles = false, bool Sample = false, int Format = 0, string Resolution = "Same as source",
    string FrameRate = "Same as source", string Preset = "Balanced", bool Autopilot = false, bool? ToneMapHdr = null,
    int? AudioTrack = null, bool MuteAudio = false, string? AudioSelection = null, int? AudioBitrateKbps = null, int? AudioChannels = null, bool PreserveHdr10 = false, string? AudioLanguages = null, string? AudioPrimaryLanguage = null, int? PrimaryAudioTrack = null, string? AudioSourceIdentity = null);

public sealed record EncodeProgress(double Percent, string Detail);

public static partial class EncodeRules
{
    public const int MinVideoKbps = 150;
    public const int AudioKbpsPerTrack = 192;
    public const double ContainerOverheadFactor = 0.985;

    public static bool UsesExtendedPipeline(int format, string resolution, string frameRate, string preset, bool autopilot) =>
        format > 1 || resolution != "Same as source" || frameRate != "Same as source" || autopilot || preset != "Balanced";

    public static bool UsesExtendedPipeline(EncodeOptions options) =>
        UsesExtendedPipeline(options.Format, options.Resolution, options.FrameRate, options.Preset, options.Autopilot);

    public static bool AreValidOptions(EncodeOptions? options) => options != null
        && !string.IsNullOrWhiteSpace(options.OutputFolder) && Path.IsPathFullyQualified(options.OutputFolder)
        && !string.IsNullOrWhiteSpace(options.Encoder) && options.Quality is >= 0 and <= 51
        && options.Format is >= 0 and <= 12 && options.TargetMegabytes is not <= 0
        && double.IsFinite(options.Start) && options.Start >= 0
        && (options.End == null || double.IsFinite(options.End.Value) && options.End > options.Start)
        && !string.IsNullOrWhiteSpace(options.Resolution) && !string.IsNullOrWhiteSpace(options.FrameRate)
        && !string.IsNullOrWhiteSpace(options.Preset) && options.AudioTrack is not < 0
        && ValidAudioLanguageShape(options) && options.PrimaryAudioTrack is not < 0
        && IsValidAudioSelection(options.AudioSelection) && options.AudioBitrateKbps is null or >= 32 and <= 320 && options.AudioChannels is null or 1 or 2;

    public static int[]? ParseAudioSelection(string? value)
    {
        if (value == null) return null;
        if (value.Length is 0 or > 1024) throw new ArgumentException("Выберите хотя бы одну аудиодорожку.");
        var parts = value.Split(',');
        if (parts.Length > 128) throw new ArgumentException("Выбрано слишком много аудиодорожек.");
        var indices = parts.Select(part => int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 0
            ? number : throw new ArgumentException("Проверьте номера аудиодорожек.")).ToArray();
        if (indices.Distinct().Count() != indices.Length) throw new ArgumentException("Аудиодорожки не должны повторяться.");
        return indices.Order().ToArray();
    }
    private static bool IsValidAudioSelection(string? value) { try { _ = ParseAudioSelection(value); return true; } catch (ArgumentException) { return false; } }
    public static int AudioBitrate(EncodeOptions options) => options.AudioBitrateKbps ?? (options.Format == 8 ? 256 : AudioKbpsPerTrack);
    private static int[] LegacyAudioIndices(MediaInfo media, EncodeOptions options) => options.StreamCopy ? Enumerable.Range(0, media.AudioTracks).ToArray()
        : !UnifiedMediaEngine.IsAudioFormat(options.Format) && options.MuteAudio ? []
        : ParseAudioSelection(options.AudioSelection) ?? (options.AudioTrack is int track ? [track] : UnifiedMediaEngine.IsAudioFormat(options.Format) ? media.AudioTracks > 0 ? [0] : [] : Enumerable.Range(0, media.AudioTracks).ToArray());

    public static int[] SelectedAudioIndices(MediaInfo media, EncodeOptions options) => LegacyAudioIndices(media, ResolveAudioOptions(media, options));

    public static int OutputAudioTracks(MediaInfo media, EncodeOptions options) => UnifiedMediaEngine.IsAnimatedFormat(options.Format) ? 0
        : options.AudioLanguages != null && !options.StreamCopy ? SelectedAudioIndices(media, options).Length : options.StreamCopy ? media.AudioTracks
        : UnifiedMediaEngine.IsAudioFormat(options.Format) ? Math.Min(1, media.AudioTracks)
        : options.MuteAudio ? 0 : ParseAudioSelection(options.AudioSelection)?.Length ?? (options.AudioTrack != null ? 1 : media.AudioTracks);

    public static void EnsureAudioAllowed(MediaInfo media, EncodeOptions options)
    {
        if (options.StreamCopy || UnifiedMediaEngine.IsAnimatedFormat(options.Format)) return;
        options = ResolveAudioOptions(media, options);
        var audioOutput = UnifiedMediaEngine.IsAudioFormat(options.Format);
        if (audioOutput && media.AudioTracks == 0) throw new ArgumentException("В исходнике нет аудиодорожки.");
        if (!audioOutput && options.MuteAudio) return;
        var selected = SelectedAudioIndices(media, options);
        if (audioOutput && selected.Length != 1) throw new ArgumentException("Для аудиоэкспорта выберите одну дорожку. Несколько языков не смешиваются автоматически.");
        if (options.Format == 6 && options.PrimaryAudioTrack != null && selected.Length > 1) throw new ArgumentException("Для AVI с несколькими дорожками выбор основной не поддерживается. Выберите MP4/MKV или одну дорожку.");
        if (options.PrimaryAudioTrack is int primary && !selected.Contains(primary)) throw new ArgumentException("Основная дорожка должна входить в выбранный набор.");
        foreach (var track in selected) if (track < 0 || track >= media.AudioTracks)
            throw new ArgumentException($"В исходнике нет аудиодорожки №{(long)track + 1}. Выберите доступную дорожку или верните выбор по умолчанию.");
    }

    public static void AddAudioMappingArguments(ICollection<string> arguments, bool videoOutput, int? audioTrack, bool muteAudio, string? selection = null)
    {
        if (videoOutput && muteAudio) { arguments.Add("-an"); return; }
        if (ParseAudioSelection(selection) is { } selected) { foreach (var track in selected) { arguments.Add("-map"); arguments.Add($"0:a:{track}"); } }
        else { arguments.Add("-map"); arguments.Add(audioTrack is int track ? $"0:a:{track}" : videoOutput ? "0:a?" : "0:a:0"); }
    }

    public static void AddAudioMetadataArguments(ICollection<string> arguments, MediaInfo media, EncodeOptions options)
    {
        options = ResolveAudioOptions(media, options);
        var selected = SelectedAudioIndices(media, options);
        for (var number = 0; number < selected.Length; number++) {
            if (options.PrimaryAudioTrack is int primary && !UnifiedMediaEngine.IsAudioFormat(options.Format)) { arguments.Add("-disposition:a:" + number.ToString(CultureInfo.InvariantCulture)); arguments.Add(selected[number] == primary ? "+default" : "-default"); }
            var track = media.AudioStreams.FirstOrDefault(item => item.Index == selected[number]); if (track == null) continue;
            // MP4/MOV names belong in handler_name. A redundant title writes a raw udta/name
            // atom that FFmpeg first misreads as a length-prefixed QuickTime string.
            var titleKey = options.Format is 0 or 2 or 3 or 5 or 8 ? "handler_name" : "title";
            foreach (var (name, value) in new[] { ("language", track.Language), (titleKey, track.Title) }) if (!string.IsNullOrWhiteSpace(value)) { arguments.Add("-metadata:s:a:" + number.ToString(CultureInfo.InvariantCulture)); arguments.Add(name + "=" + value); }
        }
    }

    public static void EnsureOutputAudioAllowed(MediaInfo media, EncodeOptions options, MediaInfo output)
    {
        if (UnifiedMediaEngine.IsAnimatedFormat(options.Format)) return;
        options = ResolveAudioOptions(media, options);
        EnsureOutputAudioAllowed(media, options, output.AudioTracks);
        if (options.StreamCopy) return;
        var codec = options.Format switch { 6 or 7 => "mp3", 9 => "pcm_s16le", 10 => "flac", _ => "aac" };
        if (output.AudioStreams.Any(track => track.Codec != codec)) throw new InvalidOperationException("Результат не сохранил выбранный аудиокодек.");
        if (options.AudioChannels is int channels && output.AudioStreams.Any(track => track.Channels != channels))
            throw new InvalidOperationException("Результат не сохранил выбранное число аудиоканалов.");
        var selected = SelectedAudioIndices(media, options);
        if (options.PrimaryAudioTrack is int primary && options.Format != 6 && !UnifiedMediaEngine.IsAudioFormat(options.Format) && output.AudioStreams.Count == selected.Length
            && output.AudioStreams.Where((track, index) => track.IsDefault != (selected[index] == primary)).Any()) throw new InvalidOperationException("Результат не сохранил основную аудиодорожку.");
        if (output.AudioStreams.Count != selected.Length) return; // Trim may legitimately contain fewer audio streams.
        for (var number = 0; number < selected.Length; number++) {
            var original = media.AudioStreams.FirstOrDefault(track => track.Index == selected[number]); if (original == null) continue;
            var actual = output.AudioStreams[number];
            var expectedChannels = options.AudioChannels ?? (options.Format is 6 or 7 ? Math.Min(2, original.Channels) : original.Channels);
            if (expectedChannels > 0 && actual.Channels != expectedChannels) throw new InvalidOperationException("Контейнер не сохранил число аудиоканалов.");
            if (options.Format is 0 or 2 or 3 or 4 or 5) {
                if (original.Language.Length == 3 && original.Language.All(char.IsAsciiLetter) && original.Language != "und" && !string.Equals(original.Language, actual.Language, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Контейнер не сохранил язык аудиодорожки.");
                if (!string.IsNullOrWhiteSpace(original.Title) && original.Title != actual.Title) throw new InvalidOperationException("Контейнер не сохранил название аудиодорожки.");
            }
        }
    }

    public static void EnsureOutputAudioAllowed(MediaInfo media, EncodeOptions options, int outputTracks)
    {
        var expected = OutputAudioTracks(media, options);
        // A valid video trim may not intersect an audio stream. Remux and audio-only output must retain their full count.
        if (outputTracks > expected || (options.StreamCopy || UnifiedMediaEngine.IsAudioFormat(options.Format)) && outputTracks != expected)
            throw new InvalidOperationException("Результат не прошёл проверку выбранных аудиодорожек.");
    }

    public static bool ShouldToneMapHdr(MediaInfo media, EncodeOptions options) =>
        media.IsHdr && !media.IsDolbyVisionProfile5 && !options.StreamCopy
        && !UnifiedMediaEngine.IsAudioFormat(options.Format) && !options.PreserveHdr10 && options.ToneMapHdr == true;

    public static void EnsureHdrAllowed(MediaInfo media, EncodeOptions options)
    {
        Hdr10Policy.EnsureInput(media, options);
        if (options.PreserveHdr10 && !options.StreamCopy && !UnifiedMediaEngine.IsAudioFormat(options.Format)) return;
        if (!media.IsHdr || options.StreamCopy || UnifiedMediaEngine.IsAudioFormat(options.Format)) return;
        if (media.IsDolbyVisionProfile5)
            throw new InvalidOperationException("Dolby Vision Profile 5 не поддерживается для конвертации в SDR. Используйте MKV без перекодирования.");
        if (options.ToneMapHdr != true)
            throw new InvalidOperationException("Для HDR включите преобразование HDR → SDR или используйте MKV без перекодирования.");
    }

    public static bool SameResultOptions(EncodeOptions? actual, EncodeOptions? target, bool isHdr)
    {
        if (actual == null || target == null) return false;
        static EncodeOptions NormalizeAudio(EncodeOptions value) {
            if (value.StreamCopy || !UnifiedMediaEngine.IsAudioFormat(value.Format) && value.MuteAudio) return value with { AudioTrack = null, MuteAudio = value.StreamCopy ? false : value.MuteAudio, AudioSelection = null, AudioBitrateKbps = null, AudioChannels = null, AudioLanguages = null, AudioPrimaryLanguage = null, PrimaryAudioTrack = null, AudioSourceIdentity = null };
            var selection = ParseAudioSelection(value.AudioSelection) ?? (value.AudioTrack is int track ? [track] : UnifiedMediaEngine.IsAudioFormat(value.Format) ? [0] : (int[]?)null);
            return value with { AudioTrack = null, AudioSelection = selection == null ? null : string.Join(',', selection), MuteAudio = false, AudioBitrateKbps = value.Format is 9 or 10 ? null : AudioBitrate(value) };
        }
        actual = NormalizeAudio(actual); target = NormalizeAudio(target);
        return isHdr && !target.StreamCopy && !UnifiedMediaEngine.IsAudioFormat(target.Format)
            ? actual with { ToneMapHdr = actual.ToneMapHdr ?? false } == target with { ToneMapHdr = target.ToneMapHdr ?? false }
            : actual with { ToneMapHdr = null, PreserveHdr10 = false } == target with { ToneMapHdr = null, PreserveHdr10 = false };
    }

    public static string? ResolveScaleDimensions(string resolution) => resolution switch
    {
        var value when value.Contains("3840", StringComparison.Ordinal) => "3840:2160",
        var value when value.Contains("1920", StringComparison.Ordinal) => "1920:1080",
        var value when value.Contains("1280", StringComparison.Ordinal) => "1280:720",
        _ => null
    };

    public static string BuildScaleFilter(string? dimensions) => dimensions is null
        ? "scale=trunc(iw/2)*2:trunc(ih/2)*2"
        : $"scale=w='min(iw,{dimensions.Split(':')[0]})':h='min(ih,{dimensions.Split(':')[1]})':force_original_aspect_ratio=decrease:force_divisible_by=2";

    public static string BuildVideoFilterChain(string? colorTransfer, string? colorPrimaries, string? colorSpace, string? colorRange, string scaleFilter, bool toneMapHdr)
    {
        if (!toneMapHdr) return scaleFilter;
        var pin = NormalizePrimaries(colorPrimaries);
        var min = NormalizeMatrix(colorSpace);
        var tin = NormalizeTransfer(colorTransfer);
        var rin = NormalizeRange(colorRange);
        return $"{scaleFilter},zscale=pin={pin}:min={min}:tin={tin}:rin={rin}:p=bt2020:m=gbr:t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=p=bt709:t=bt709:m=bt709:r=tv,format=yuv420p";
    }

    public static void AddSdrColorMetadataArguments(ICollection<string> arguments)
    {
        arguments.Add("-color_primaries"); arguments.Add("bt709");
        arguments.Add("-color_trc"); arguments.Add("bt709");
        arguments.Add("-colorspace"); arguments.Add("bt709");
        arguments.Add("-color_range"); arguments.Add("tv");
    }

    private static string NormalizePrimaries(string? value) => value?.ToLowerInvariant() switch
    {
        "bt709" => "bt709",
        "smpte431" => "smpte431",
        "smpte432" => "smpte432",
        _ => "bt2020"
    };

    private static string NormalizeMatrix(string? value) => value?.ToLowerInvariant() switch
    {
        "bt2020c" or "bt2020_cl" => "bt2020c",
        "bt709" => "bt709",
        _ => "bt2020nc"
    };

    private static string NormalizeTransfer(string? value) => value?.ToLowerInvariant() switch
    {
        "arib-std-b67" => "arib-std-b67",
        "bt2020-10" or "bt2020_10" => "bt2020-10",
        "bt2020-12" or "bt2020_12" => "bt2020-12",
        _ => "smpte2084"
    };

    private static string NormalizeRange(string? value) => value?.ToLowerInvariant() switch
    {
        "pc" or "full" => "pc",
        _ => "tv"
    };

    public static double Duration(MediaInfo media, EncodeOptions options)
    {
        if (!double.IsFinite(media.Duration) || !double.IsFinite(options.Start) || options.Start < 0 || options.Start >= media.Duration) throw new ArgumentException("Начало диапазона за пределами видео.");
        var end = options.End ?? media.Duration;
        if (!double.IsFinite(end) || end > media.Duration + .05 || end <= options.Start) throw new ArgumentException("Конец должен быть после начала и в пределах видео.");
        return options.Sample ? Math.Min(15, end - options.Start) : end - options.Start;
    }

    public static int MinimumTargetMegabytes(double duration, int audioTracks, int audioKbpsPerTrack = AudioKbpsPerTrack) =>
        !double.IsFinite(duration) || duration <= 0
            ? 1
            : Math.Max(1, (int)Math.Ceiling(duration * (MinVideoKbps + Math.Max(0, audioTracks) * (double)audioKbpsPerTrack) / (8_000 * ContainerOverheadFactor)));

    public static int TargetVideoBitrate(int megabytes, double duration, int audioTracks, int audioKbpsPerTrack = AudioKbpsPerTrack)
    {
        if (megabytes <= 0 || !double.IsFinite(duration) || duration <= 0 || audioTracks < 0) throw new ArgumentException("Размер и длительность должны быть больше нуля.");
        var bitrate = (int)(megabytes * 8_000d * ContainerOverheadFactor / duration - audioTracks * audioKbpsPerTrack);
        if (bitrate < MinVideoKbps) throw new ArgumentException("Для такой длительности размер слишком мал. Увеличьте размер или обрежьте видео.");
        return bitrate;
    }

    public static int CalculateTargetVideoKbps(long targetBytes, double durationSeconds, int audioTracks, int audioKbpsPerTrack = AudioKbpsPerTrack)
    {
        if (targetBytes <= 0 || durationSeconds <= 0) return 2500;
        var audioKbps = Math.Max(0, audioTracks) * audioKbpsPerTrack;
        var totalKbps = targetBytes * 8d / durationSeconds / 1000d;
        return Math.Max(MinVideoKbps, (int)Math.Round(totalKbps * ContainerOverheadFactor - audioKbps));
    }

    public static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
