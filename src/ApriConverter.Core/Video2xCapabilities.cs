namespace ApriConverter.Core;

using ApriConverter.Core.Abstractions;

/// <summary>Session-lifetime cache of whether RealESRGAN upscaling is available on this machine
/// (needs a Vulkan-capable GPU — there is no CPU fallback). Populated once, async,
/// non-blocking, shortly after app startup — mirrors HardwareCapabilities exactly.</summary>
public sealed class Video2xCapabilities
{
    public bool IsAvailable { get; private set; }

    /// <summary>True when the video2x binary itself couldn't be located (missing/quarantined
    /// install) — as opposed to the binary being present but reporting no Vulkan-capable GPU.
    /// Set before the (slower) availability probe runs, so it's meaningful even while
    /// <see cref="HasDetected"/> is still false.</summary>
    public bool IsBinaryMissing { get; private set; }

    /// <summary>True once <see cref="DetectAsync"/> has completed at least once. Callers should
    /// treat <see cref="IsAvailable"/> as "unknown, still checking" rather than "false" until
    /// this flips — DetectAsync spawns a process and can take a few seconds on a cold cache.</summary>
    public bool HasDetected { get; private set; }

    public event EventHandler? Detected;

    public async Task DetectAsync(IVideo2xService service, CancellationToken cancellationToken = default)
    {
        IsBinaryMissing = !service.IsBinaryPresent();
        IsAvailable = await service.IsUpscaleAvailableAsync(cancellationToken);
        HasDetected = true;
        Detected?.Invoke(this, EventArgs.Empty);
    }
}
