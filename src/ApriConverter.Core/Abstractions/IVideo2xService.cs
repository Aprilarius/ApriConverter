namespace ApriConverter.Core.Abstractions;

using ApriConverter.Core.Models;

public interface IVideo2xService
{
    /// <summary>Wraps "video2x --list-devices" — true if at least one Vulkan-capable GPU is
    /// listed. RealESRGAN has no CPU fallback; this is the one gate the whole Upscale section
    /// depends on before showing any add-file UI.</summary>
    Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default);

    /// <summary>Cheap, synchronous check for whether the video2x binary itself can be located
    /// (no process spawn) — lets callers distinguish "binary missing/quarantined" from "no
    /// Vulkan-capable GPU" when <see cref="IsUpscaleAvailableAsync"/> returns false, since those
    /// two failure modes need different messaging.</summary>
    bool IsBinaryPresent();

    Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default);
}
