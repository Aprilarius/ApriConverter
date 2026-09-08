using System.Collections.ObjectModel;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public partial class BenchmarkViewModel : ObservableObject
{
    private readonly IHardwareBenchmarkService _benchmarkService;
    private readonly SettingsViewModel _settingsViewModel;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private int _recommendedConcurrency;
    [ObservableProperty] private bool _hasResults;

    public ObservableCollection<BenchmarkResult> Results { get; } = new();

    public BenchmarkViewModel(IHardwareBenchmarkService benchmarkService, SettingsViewModel settingsViewModel)
    {
        _benchmarkService = benchmarkService;
        _settingsViewModel = settingsViewModel;
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        IsRunning = true;
        HasResults = false;
        Results.Clear();
        try
        {
            var progress = new Progress<string>(status => StatusText = status);
            var report = await _benchmarkService.RunAsync(progress);
            foreach (var result in report.Results)
                Results.Add(result);
            RecommendedConcurrency = report.RecommendedConcurrency;
            HasResults = true;
            StatusText = "Готово";
        }
        catch (Exception ex)
        {
            StatusText = $"Не удалось выполнить проверку: {ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

    [RelayCommand]
    private void ApplyRecommendation()
    {
        _settingsViewModel.SimultaneousConversions = RecommendedConcurrency;
    }
}
