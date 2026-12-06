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
    public void Pause()
    {
        lock (sync) {
            if (paused) return;
            paused = true;
            List<int>? stale = null;
            foreach (var (id, p) in processes) { if (!Suspend(p)) (stale ??= []).Add(id); }
            if (stale != null) foreach (var id in stale) processes.Remove(id);
        }
    }
    public void Resume()
    {
        lock (sync) {
            if (!paused) return;
            paused = false;
            List<int>? stale = null;
            foreach (var (id, p) in processes) { if (!Resume(p)) (stale ??= []).Add(id); }
            if (stale != null) foreach (var id in stale) processes.Remove(id);
        }
    }
    private static bool Suspend(Process p)
    {
        try {
            if (p.HasExited) return false;
            if (OperatingSystem.IsWindows()) _ = NtSuspendProcess(p.Handle);
            return true;
        } catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }
    }
    private static bool Resume(Process p)
    {
        try {
            if (p.HasExited) return false;
            if (OperatingSystem.IsWindows()) _ = NtResumeProcess(p.Handle);
            return true;
        } catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }
    }
    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(nint handle);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(nint handle);
}
