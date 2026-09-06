namespace ApriConverter.Core.Exceptions;

public sealed class FFmpegConversionException : Exception
{
    public string RawFFmpegOutput { get; }

    public FFmpegConversionException(string rawOutput)
        : base("FFmpeg conversion failed.")
    {
        RawFFmpegOutput = rawOutput;
    }
}
