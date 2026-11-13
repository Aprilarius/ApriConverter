using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class FailureMessageChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "failure-message"); Directory.CreateDirectory(folder);
        var engine = new MediaEngine(tools); var source = Path.Combine(folder, "source.mp4");
        engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-nostdin", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=15", "-c:v", "libx264", "-preset", "ultrafast", "-threads", "2", source]).GetAwaiter().GetResult();
        var media = engine.ProbeAsync(source).GetAwaiter().GetResult();
        string Hash() { using var file = File.OpenRead(source); return Convert.ToHexString(SHA256.HashData(file)); }
        var original = Hash();
        async Task<ConversionBatchFailedException> FailAsync(string output, bool adapter)
        {
            Directory.CreateDirectory(output); var killed = false;
            void Kill(double percent)
            {
                if (killed || percent is <= 3 or >= 80 || !Directory.EnumerateFiles(output, "*.mkv", SearchOption.AllDirectories).Any(path => new FileInfo(path).Length >= 128 * 1024)) return;
                foreach (var process in Process.GetProcessesByName("ffmpeg")) using (process) {
                    if (Parent(process) != Environment.ProcessId || !string.Equals(process.MainModule?.FileName, engine.Ffmpeg, StringComparison.OrdinalIgnoreCase)) continue;
                    process.Kill(true); killed = true;
                }
            }
            var context = new ProcessingContext(tools, Path.Combine(folder, adapter ? "adapter-state" : "direct-state"), Path.Combine(folder, "downloads"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try {
                if (adapter) await new UnifiedMediaEngine(context).EncodeAsync(media, new(output, Format: 4, Preset: "Best quality", Quality: 18), new InlineProgress<EncodeProgress>(p => Kill(p.Percent)), timeout.Token, new(1, ProcessPriorityClass.BelowNormal));
                else await new ConversionService(context).ConvertAsync([new() { SourcePath = source, Name = media.Name, FileSizeBytes = media.Bytes, DurationSeconds = media.Duration }], new() { OutputFormat = "MKV", UseGpuAcceleration = false, EnablePerformanceAutopilot = false, EnableSmartRemux = false, CpuThreadCount = 1, EncodingPreset = "Best quality", Quality = 18 }, output, new InlineProgress<ConversionProgress>(p => Kill(p.FilePercent)), timeout.Token);
            } catch (ConversionBatchFailedException error) when (killed) { return error; }
            throw new Exception("Owned writer failure was not observed");
        }
        test("adapter_writer_failure_does_not_claim_deleted_partial", () => {
            var output = Path.Combine(folder, "adapter"); var error = FailAsync(output, true).GetAwaiter().GetResult();
            if (error.Message.Contains("kept at:", StringComparison.Ordinal) || error.IncompleteOutputPaths.Count != 0) throw new Exception("Adapter reported an incomplete file that its cleanup deletes");
            if (Directory.EnumerateFileSystemEntries(output).Any() || original != Hash()) throw new Exception("Adapter published/leaked output or changed source");
        });
        test("direct_conversion_service_keeps_recoverable_partial", () => {
            var error = FailAsync(Path.Combine(folder, "direct"), false).GetAwaiter().GetResult();
            if (error.IncompleteOutputPaths.Count != 1 || !File.Exists(error.IncompleteOutputPaths[0]) || !error.Message.Contains(error.IncompleteOutputPaths[0], StringComparison.Ordinal) || original != Hash()) throw new Exception("Direct service lost its recoverable output contract");
        });
    }
    [StructLayout(LayoutKind.Sequential)] private struct BasicInfo { public nint Reserved, Peb, Reserved2, Reserved3, Pid, ParentPid; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int infoClass, ref BasicInfo info, int length, out int returned);
    private static long Parent(Process process)
    {
        try { var info = new BasicInfo(); return NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<BasicInfo>(), out _) == 0 ? info.ParentPid.ToInt64() : -1; }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { return -1; }
    }
}
