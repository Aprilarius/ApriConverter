namespace ApriConverter.Core.Exceptions;

public sealed class YtDlpNotFoundException : Exception
{
    public YtDlpNotFoundException()
        : base("yt-dlp binary not found.")
    {
    }
}
