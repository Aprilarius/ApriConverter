namespace ApriConverter.Core.Exceptions;

public sealed class FFmpegNotFoundException : Exception
{
    public FFmpegNotFoundException()
        : base("FFmpeg binaries not found. Specify the path in settings.")
    {
    }
}
