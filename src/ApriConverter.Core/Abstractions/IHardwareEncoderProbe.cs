using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IHardwareEncoderProbe
{
    Task<IReadOnlyList<HardwareEncoderKind>> DetectAvailableEncodersAsync(CancellationToken cancellationToken = default);
}
