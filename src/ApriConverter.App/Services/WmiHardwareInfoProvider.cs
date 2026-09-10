using System.Management;
using System.Runtime.InteropServices;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Services;

public sealed class WmiHardwareInfoProvider : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo()
    {
        // WMI can be entirely unavailable — a locked-down corporate GPO, a corrupted WMI
        // repository, or a restricted sandbox/container environment all disable or break it.
        // This provider is constructed synchronously inside HardwareInfoViewModel's constructor,
        // which MainViewModel's own constructor chain pulls in via DI at app startup — an
        // unguarded ManagementException/COMException/UnauthorizedAccessException here previously
        // meant the ENTIRE APP FAILED TO LAUNCH on any such machine, not just the (separately
        // already-guarded) Benchmark screen that also calls this. Environment.ProcessorCount
        // needs no WMI at all, so that one field stays accurate even in the total-failure case.
        try
        {
            var cpuName = QuerySingle("SELECT Name FROM Win32_Processor", "Name") ?? Resources.Strings.Hardware_UnknownCpu;
            var gpuNames = QueryMultiple("SELECT Name FROM Win32_VideoController", "Name");
            var totalRamRaw = QuerySingle("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", "TotalPhysicalMemory");
            var totalRamBytes = long.TryParse(totalRamRaw, out var ram) ? ram : 0L;

            return new HardwareInfo(cpuName, gpuNames, totalRamBytes, Environment.ProcessorCount);
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            return new HardwareInfo(Resources.Strings.Hardware_UnknownCpu, Array.Empty<string>(), 0, Environment.ProcessorCount);
        }
    }

    private static string? QuerySingle(string query, string property)
    {
        using var searcher = new ManagementObjectSearcher(query);
        foreach (ManagementBaseObject obj in searcher.Get())
            return obj[property]?.ToString();
        return null;
    }

    private static IReadOnlyList<string> QueryMultiple(string query, string property)
    {
        var results = new List<string>();
        using var searcher = new ManagementObjectSearcher(query);
        foreach (ManagementBaseObject obj in searcher.Get())
        {
            var value = obj[property]?.ToString();
            if (!string.IsNullOrWhiteSpace(value))
                results.Add(value);
        }
        return results;
    }
}
