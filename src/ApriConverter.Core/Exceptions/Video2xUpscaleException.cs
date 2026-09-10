namespace ApriConverter.Core.Exceptions;

public sealed class Video2xUpscaleException : Exception
{
    public string RawOutput { get; }

    public Video2xUpscaleException(string rawOutput)
        : base("video2x failed: " + rawOutput)
    {
        RawOutput = rawOutput;
    }
}
