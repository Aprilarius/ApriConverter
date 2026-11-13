using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Apriconverter.Core;

/// <summary>Owns only child processes started by this conversion coordinator.</summary>
public sealed class ProcessSupervisor
{
    private readonly object sync = new();
    private readonly Dictionary<int, Process> processes = [];
    private bool paused;
    public void Start(Process process)
    {
        lock (sync) {
            process.Start(); var id = process.Id; processes[id] = process;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => { lock (sync) processes.Remove(id); };
            if (process.HasExited) processes.Remove(id);
            else if (paused) Suspend(process);
        }
    }
    public void Pause() { lock (sync) { if (paused) return; paused = true; foreach (var p in processes.Values) Suspend(p); } }
    public void Resume() { lock (sync) { if (!paused) return; paused = false; foreach (var p in processes.Values) Resume(p); } }
    private static void Suspend(Process p) { try { if (OperatingSystem.IsWindows() && !p.HasExited) _ = NtSuspendProcess(p.Handle); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
    private static void Resume(Process p) { try { if (OperatingSystem.IsWindows() && !p.HasExited) _ = NtResumeProcess(p.Handle); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(nint handle);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(nint handle);
}
