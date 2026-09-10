namespace ApriConverter.Core.Abstractions;

using ApriConverter.Core.Models;

public interface IVideo2xService
{
    /// <summary>Wraps "video2x --list-devices" — true if at least one Vulkan-capable GPU is
    /// listed. RealESRGAN has no CPU fallback; this is the one gate the whole Upscale section
    /// depends on before showing any add-file UI.</summary>
    Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default);

    Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default);
}
