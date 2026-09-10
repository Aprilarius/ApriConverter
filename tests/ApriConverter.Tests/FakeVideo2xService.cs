using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.Tests;

/// <summary>Controllable fake IVideo2xService for UpscaleQueueViewModel tests — never actually
/// shells out to video2x.</summary>
internal sealed class FakeVideo2xService : IVideo2xService
{
    public bool IsAvailableResult { get; set; } = true;
    public bool BinaryPresentResult { get; set; } = true;
    public Exception? ThrowOnUpscale { get; set; }
    public List<UpscaleJob> UpscaledJobs { get; } = new();
    public TaskCompletionSource<bool>? BlockUpscaleUntil { get; set; }
    public UpscaleProgress? ProgressToReportBeforeCompleting { get; set; }

    public Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(IsAvailableResult);

    public bool IsBinaryPresent() => BinaryPresentResult;

    public async Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default)
    {
        UpscaledJobs.Add(job);
        if (ThrowOnUpscale is not null) throw ThrowOnUpscale;
        if (ProgressToReportBeforeCompleting is not null)
            progress.Report(ProgressToReportBeforeCompleting);
        if (BlockUpscaleUntil is not null)
        {
            using var registration = cancellationToken.Register(() => BlockUpscaleUntil.TrySetCanceled(cancellationToken));
            await BlockUpscaleUntil.Task;
        }
        progress.Report(new UpscaleProgress(100, 20, 20, 30, TimeSpan.Zero));
    }
}
