namespace ApriConverter.Core.Abstractions;

public interface IThumbnailService
{
    Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default);
}
