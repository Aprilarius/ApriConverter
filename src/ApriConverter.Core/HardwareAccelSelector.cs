using ApriConverter.Core.Models;

namespace ApriConverter.Core;

/// <summary>Decides which (if any) hardware encoder to use for a job, given the user's
/// preference and what actually probed as working on this machine (HardwareCapabilities).</summary>
public static class HardwareAccelSelector
{
    public static HardwareEncoderKind? Select(
        VideoCodec codec,
        bool gpuAccelerationEnabled,
        string preferredHardwareAccel,
        IReadOnlyList<HardwareEncoderKind> availableEncoders)
    {
        if (!gpuAccelerationEnabled || preferredHardwareAccel == "None")
            return null;
        if (codec != VideoCodec.H264 && codec != VideoCodec.H265)
            return null;

        var candidates = codec == VideoCodec.H264
            ? new[] { HardwareEncoderKind.NvencH264, HardwareEncoderKind.QsvH264, HardwareEncoderKind.AmfH264 }
            : new[] { HardwareEncoderKind.NvencHevc, HardwareEncoderKind.QsvHevc, HardwareEncoderKind.AmfHevc };

        if (preferredHardwareAccel != "Auto")
        {
            var vendorPrefix = preferredHardwareAccel switch
            {
                "Nvenc" => "Nvenc",
                "QuickSync" => "Qsv",
                "Amf" => "Amf",
                _ => null
            };
            if (vendorPrefix is null) return null;

            foreach (var candidate in candidates)
            {
                if (candidate.ToString().StartsWith(vendorPrefix, StringComparison.Ordinal) && availableEncoders.Contains(candidate))
                    return candidate;
            }
            // User explicitly asked for a vendor that isn't available — don't silently
            // substitute a different one; fall back to software encoding instead.
            return null;
        }

        foreach (var candidate in candidates)
        {
            if (availableEncoders.Contains(candidate))
                return candidate;
        }
        return null;
    }
}
