using Microsoft.Win32;

namespace Apriconverter.Core.Processing;

public enum HardwareEncoderBackend
{
    Cpu,
    NvidiaNvenc,
    AmdAmf,
    IntelQuickSync
}

public sealed record HardwareEncoderInfo(
    HardwareEncoderBackend Backend,
    string Label,
    string AdapterName);

public sealed class HardwareAccelerationService
{
    private const string DisplayAdapterRegistryPath =
        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly IReadOnlyList<HardwareEncoderInfo> encoders;

    public HardwareAccelerationService()
    {
        encoders = OperatingSystem.IsWindows() ? DetectInstalledEncoders() : [];
    }

    public IReadOnlyList<HardwareEncoderInfo> AvailableEncoders => encoders;
    public bool IsAvailable => encoders.Count > 0;
    public HardwareEncoderInfo? Recommended => encoders.Count > 0 ? encoders[0] : null;
    public string AdapterName => Recommended?.AdapterName ?? "CPU encoding";
    public string StatusText => Recommended is null
        ? "No supported GPU encoder detected"
        : $"{Recommended.Label} · {Recommended.AdapterName}";

    public IReadOnlyList<HardwareEncoderBackend> ResolveCandidates(string preference)
    {
        preference ??= "Auto";
        if (preference.Equals("CPU only", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var requested = preference switch
        {
            var value when value.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) =>
                HardwareEncoderBackend.NvidiaNvenc,
            var value when value.Contains("AMD", StringComparison.OrdinalIgnoreCase) =>
                HardwareEncoderBackend.AmdAmf,
            var value when value.Contains("Intel", StringComparison.OrdinalIgnoreCase) =>
                HardwareEncoderBackend.IntelQuickSync,
            _ => (HardwareEncoderBackend?)null
        };

        if (requested is not null)
        {
            return encoders.Where(item => item.Backend == requested).Select(item => item.Backend).ToArray();
        }

        return encoders.Select(item => item.Backend).ToArray();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static List<HardwareEncoderInfo> DetectInstalledEncoders()
    {
        var results = new List<HardwareEncoderInfo>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(DisplayAdapterRegistryPath);
            if (root is null)
            {
                return results;
            }

            foreach (var subKeyName in root.GetSubKeyNames())
            {
                string? name;
                try
                {
                    using var adapterKey = root.OpenSubKey(subKeyName);
                    name = adapterKey?.GetValue("DriverDesc") as string;
                }
                catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException)
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                {
                    AddUnique(results, new(HardwareEncoderBackend.NvidiaNvenc, "NVIDIA NVENC", name));
                }
                else if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase)
                         || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
                {
                    AddUnique(results, new(HardwareEncoderBackend.AmdAmf, "AMD AMF", name));
                }
                else if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase)
                         && (name.Contains("Graphics", StringComparison.OrdinalIgnoreCase)
                             || name.Contains("Arc", StringComparison.OrdinalIgnoreCase)))
                {
                    AddUnique(results, new(HardwareEncoderBackend.IntelQuickSync, "Intel Quick Sync", name));
                }
            }
        }
        catch (System.Security.SecurityException)
        {
            // Registry access can be restricted. CPU fallback remains available.
        }
        catch (UnauthorizedAccessException)
        {
            // Registry access can be restricted. CPU fallback remains available.
        }

        return results;
    }

    private static void AddUnique(List<HardwareEncoderInfo> results, HardwareEncoderInfo candidate)
    {
        if (results.All(item => item.Backend != candidate.Backend))
        {
            results.Add(candidate);
        }
    }
}
