namespace ApriConverter.Core;

using ApriConverter.Core.Abstractions;

/// <summary>Session-lifetime cache of whether RealESRGAN upscaling is available on this machine
/// (needs a Vulkan-capable GPU — there is no CPU fallback). Populated once, async,
/// non-blocking, shortly after app startup — mirrors HardwareCapabilities exactly.</summary>
public sealed class Video2xCapabilities
{
    public bool IsAvailable { get; private set; }

    public event EventHandler? Detected;

    public async Task DetectAsync(IVideo2xService service, CancellationToken cancellationToken = default)
    {
        IsAvailable = await service.IsUpscaleAvailableAsync(cancellationToken);
        Detected?.Invoke(this, EventArgs.Empty);
    }
}
