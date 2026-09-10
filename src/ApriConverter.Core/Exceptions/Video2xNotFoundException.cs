namespace ApriConverter.Core.Exceptions;

public sealed class Video2xNotFoundException : Exception
{
    public Video2xNotFoundException()
        : base("video2x.exe not found. Reinstall the app or check the tools/video2x folder.")
    {
    }
}
