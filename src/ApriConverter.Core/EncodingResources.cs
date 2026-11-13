using System.Diagnostics;

namespace Apriconverter.Core;

public sealed record EncodingResources(int Threads, ProcessPriorityClass Priority)
{
    public static EncodingResources Default => new(Math.Max(1, Environment.ProcessorCount / 2), ProcessPriorityClass.Normal);
    public EncodingResources Normalize() => new(Math.Clamp(Threads, 1, Environment.ProcessorCount), Priority is ProcessPriorityClass.BelowNormal or ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal ? Priority : ProcessPriorityClass.Normal);
    public bool Apply(Process process)
    {
        try { process.PriorityClass = Normalize().Priority; return true; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { return false; }
    }
}

public sealed record QueueResourcePlan(int TotalThreads, int ParallelJobs, EncodingResources PerJob)
{
    public static QueueResourcePlan Create(int profile, int requestedThreads, int requestedJobs, int logicalProcessors)
    {
        var cpu = Math.Max(1, logicalProcessors);
        var automatic = profile switch { 0 => Math.Max(1, cpu / 4), 2 => cpu, _ => Math.Max(1, cpu / 2) };
        var total = requestedThreads <= 0 ? automatic : Math.Clamp(requestedThreads, 1, cpu);
        var jobs = Math.Clamp(requestedJobs, 1, Math.Min(4, total));
        var priority = profile switch { 0 => ProcessPriorityClass.BelowNormal, 2 => ProcessPriorityClass.AboveNormal, _ => ProcessPriorityClass.Normal };
        return new(total, jobs, new(Math.Max(1, total / jobs), priority));
    }
}
