using System.Runtime.InteropServices;
using Microsoft.Win32;
using Apriconverter.Core.Processing;

namespace Apriconverter.Core;

public sealed record SystemSnapshot(string Cpu, int LogicalProcessors, ulong RamBytes, string Adapters, string Platform)
{
    public static SystemSnapshot Read()
    {
        var cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "CPU";
        ulong ram = 0;
        if (OperatingSystem.IsWindows()) {
            try { using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"); cpu = (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? cpu; }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (GlobalMemoryStatusEx(ref memory)) ram = memory.TotalPhysical;
        }
        var adapters = new HardwareAccelerationService().AvailableEncoders.Select(a => a.AdapterName).Distinct().ToArray();
        return new(cpu, Environment.ProcessorCount, ram, adapters.Length == 0 ? "Совместимые GPU не обнаружены" : string.Join(" / ", adapters), $"{Environment.OSVersion} · {RuntimeInformation.ProcessArchitecture}");
    }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtended;
    }
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}

public sealed record EncoderCapability(string Encoder, string Label, bool Available, string Detail)
{
    public string State => Available ? "Проба пройдена" : "Проба не пройдена";
}

public sealed class SystemDiagnostics(string toolsDirectory, EncodingResources? resources = null)
{
    public async Task<IReadOnlyList<EncoderCapability>> CheckEncodersAsync(IProgress<string>? progress, CancellationToken token)
    {
        var policy = (resources ?? new EncodingResources(2, System.Diagnostics.ProcessPriorityClass.BelowNormal)).Normalize();
        var engine = new MediaEngine(toolsDirectory, resources: policy);
        var threads = Math.Min(2, policy.Threads).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var candidates = new List<(string id, string label)> { ("libx264", "CPU · H.264"), ("libx265", "CPU · HEVC"), ("libaom-av1", "CPU · AV1") };
        foreach (var adapter in new HardwareAccelerationService().AvailableEncoders) {
            var suffix = adapter.Backend switch { HardwareEncoderBackend.AmdAmf => "amf", HardwareEncoderBackend.NvidiaNvenc => "nvenc", _ => "qsv" };
            candidates.AddRange(new[] { ("h264_" + suffix, adapter.Label + " · H.264"), ("hevc_" + suffix, adapter.Label + " · HEVC"), ("av1_" + suffix, adapter.Label + " · AV1") });
        }
        var results = new List<EncoderCapability>();
        foreach (var candidate in candidates) {
            token.ThrowIfCancellationRequested(); progress?.Report("Проверяем " + candidate.label);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try {
                var args = new List<string> { "-v", "error", "-nostdin", "-f", "lavfi", "-i", "color=s=640x360:r=25:d=0.12", "-an", "-threads", threads, "-c:v", candidate.id };
                if (candidate.id == "libx265") args.AddRange(["-x265-params", $"pools={threads}:frame-threads=1"]);
                if (candidate.id == "libaom-av1") args.AddRange(["-cpu-used", "8"]);
                args.AddRange(["-f", "null", "-"]);
                await engine.RunToolAsync(engine.Ffmpeg, args, timeout.Token);
                results.Add(new(candidate.id, candidate.label, true, "Реальное кодирование 3 кадров. Скорость большого файла не оценивается этой пробой."));
            }
            catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); results.Add(new(candidate.id, candidate.label, false, "Истекло время проверки.")); }
            catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) {
                var text = e.Message.Replace('\r', ' ').Replace('\n', ' ').Trim();
                results.Add(new(candidate.id, candidate.label, false, text.Length > 480 ? text[..360] + " … " + text[^100..] : text));
            }
        }
        return results;
    }
}
