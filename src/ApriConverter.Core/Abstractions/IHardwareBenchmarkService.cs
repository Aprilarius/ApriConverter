using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IHardwareBenchmarkService
{
    Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default);
}
