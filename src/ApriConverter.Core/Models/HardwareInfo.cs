namespace ApriConverter.Core.Models;

public sealed record HardwareInfo(string CpuName, IReadOnlyList<string> GpuNames, long TotalRamBytes, int LogicalProcessorCount);
