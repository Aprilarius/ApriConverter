namespace ApriConverter.Core.Models;

public enum ContainerFormat { Mp4, Mkv, Avi, Mov, WebM, Flv, Wmv }
public enum VideoCodec { H264, H265, Vp9, Av1, Copy }
public enum AudioCodec { Aac, Mp3, Opus, Copy }

public sealed record EncodingSettings
{
    public required ContainerFormat Container { get; init; }
    public required VideoCodec VideoCodec { get; init; }
    public required AudioCodec AudioCodec { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public required int VideoBitrateKbps { get; init; }
    public required int AudioBitrateKbps { get; init; }
    public double? Fps { get; init; }
}
