using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IMediaProbe
{
    Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default);
}
