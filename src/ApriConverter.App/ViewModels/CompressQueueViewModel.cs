using ApriConverter.App.Abstractions;
using ApriConverter.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace ApriConverter.App.ViewModels;

/// <summary>Identical to QueueViewModel in every way — exists purely as a distinct type so the
/// DI container can register two independent singletons (Convert's queue and Compression's
/// queue) without ambiguity. GetRequiredService&lt;QueueViewModel&gt;() cannot otherwise tell
/// two same-typed registrations apart.</summary>
public sealed class CompressQueueViewModel : QueueViewModel
{
    public CompressQueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, IJobDefaultsSource jobDefaults,
        ILogger<QueueViewModel>? logger = null, ISettingsStore? settingsStore = null, Action<string>? notifyBatchFinished = null,
        IThumbnailService? thumbnailService = null)
        : base(mediaProbe, engine, jobDefaults, logger, settingsStore, notifyBatchFinished, thumbnailService)
    {
    }
}
