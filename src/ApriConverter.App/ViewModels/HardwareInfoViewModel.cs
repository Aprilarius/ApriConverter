using System.Globalization;
using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class HardwareInfoViewModel : ObservableObject
{
    [ObservableProperty] private string _cpuName = string.Empty;
    [ObservableProperty] private string _gpuNames = string.Empty;
    [ObservableProperty] private string _totalRam = string.Empty;

    public HardwareInfoViewModel(IHardwareInfoProvider provider)
    {
        var info = provider.GetHardwareInfo();
        CpuName = info.CpuName;
        GpuNames = string.Join(", ", info.GpuNames);
        var gigabytes = info.TotalRamBytes / (1024.0 * 1024 * 1024);
        TotalRam = $"{gigabytes.ToString("F1", CultureInfo.InvariantCulture)} ГБ";
    }
}
