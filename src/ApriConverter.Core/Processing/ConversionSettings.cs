namespace Apriconverter.Core.Processing;

public sealed class ConversionSettings
{
    internal SubtitleRenderContext? SubtitleRender { get; set; }
    public int? Quality { get; set; }
    public long? TargetBytes { get; set; }
    public double TrimStart { get; set; }
    public double? TrimDuration { get; set; }
    public int AudioTracks { get; set; } = 1;
    public int? AudioTrack { get; set; }
    public int? PrimaryAudioTrack { get; set; }
    public bool MuteAudio { get; set; }
    public string? AudioSelection { get; set; }
    public int? AudioBitrateKbps { get; set; }
    public int? AudioChannels { get; set; }
    internal IReadOnlyList<AudioTrackInfo> AudioMetadata { get; set; } = [];
    public string OutputFormat { get; set; } = "MP4";
    public string Resolution { get; set; } = "Same as source";
    public string Codec { get; set; } = "H.264 (AVC)";
    public string Bitrate { get; set; } = "Auto";
    public string FrameRate { get; set; } = "Same as source";
    public double CompressionLevel { get; set; } = 70;
    public bool UseGpuAcceleration { get; set; } = true;
    public string HardwareEncoder { get; set; } = "Auto";
    public int CpuThreadCount { get; set; } = Environment.ProcessorCount;
    public System.Diagnostics.ProcessPriorityClass ProcessPriority { get; set; } = System.Diagnostics.ProcessPriorityClass.Normal;
    public string EncodingPreset { get; set; } = "Maximum speed";
    public int ParallelJobs { get; set; } = 1;
    public bool VerifyOutput { get; set; } = true;
    // Adapters that own staging cleanup must not advertise recovery paths they remove.
    internal bool PreserveIncompleteOutputs { get; set; } = true;
    // Staging adapters perform this check before their own final public Move.
    internal bool ValidateBeforePublication { get; set; } = true;
    public bool EnableLivePreview { get; set; }
    public bool EnableSmartRemux { get; set; } = true;
    public bool EnablePerformanceAutopilot { get; set; } = true;
    public bool ToneMapHdr { get; set; }
    internal bool PreserveHdr10 { get; set; }
    internal Hdr10Metadata? Hdr10 { get; set; }
    public string SourceColorTransfer { get; set; } = "";
    public string SourceColorPrimaries { get; set; } = "";
    public string SourceColorSpace { get; set; } = "";
    public string SourceColorRange { get; set; } = "";
}
