using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IConversionEngine
{
    Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}
