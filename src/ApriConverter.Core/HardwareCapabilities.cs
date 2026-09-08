using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.Core;

/// <summary>Session-lifetime cache of which hardware encoders actually work on this machine.
/// Populated once (async, non-blocking) shortly after app startup — see App.xaml.cs.</summary>
public sealed class HardwareCapabilities
{
    public IReadOnlyList<HardwareEncoderKind> AvailableEncoders { get; private set; } = Array.Empty<HardwareEncoderKind>();

    public event EventHandler? Detected;

    public async Task DetectAsync(IHardwareEncoderProbe probe, CancellationToken cancellationToken = default)
    {
        AvailableEncoders = await probe.DetectAvailableEncodersAsync(cancellationToken);
        Detected?.Invoke(this, EventArgs.Empty);
    }
}
