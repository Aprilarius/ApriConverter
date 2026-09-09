namespace ApriConverter.Core.Exceptions;

/// <summary>Wraps yt-dlp's own stderr text — mirrors FFmpegConversionException's shape so the
/// same "translate raw tool output into a friendly message" pattern applies to both engines.</summary>
public sealed class YtDlpDownloadException : Exception
{
    public string RawOutput { get; }

    public YtDlpDownloadException(string rawOutput) : base(rawOutput)
    {
        RawOutput = rawOutput;
    }
}
