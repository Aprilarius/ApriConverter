using System.Management;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Services;

public sealed class WmiHardwareInfoProvider : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo()
    {
        var cpuName = QuerySingle("SELECT Name FROM Win32_Processor", "Name") ?? "Неизвестный CPU";
        var gpuNames = QueryMultiple("SELECT Name FROM Win32_VideoController", "Name");
        var totalRamRaw = QuerySingle("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", "TotalPhysicalMemory");
        var totalRamBytes = long.TryParse(totalRamRaw, out var ram) ? ram : 0L;

        return new HardwareInfo(cpuName, gpuNames, totalRamBytes, Environment.ProcessorCount);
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
