using System.Collections.ObjectModel;
using System.Linq;
using ApriConverter.App.Resources;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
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
    [ObservableProperty] private bool _hasError;

    public bool ShowStatus => IsRunning || HasError;

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ShowStatus));
    partial void OnHasErrorChanged(bool value) => OnPropertyChanged(nameof(ShowStatus));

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
        HasError = false;
        Results.Clear();
        try
        {
            // The service reports just the encoder's own label (e.g. "CPU (libx264)") — it has no
            // localization dependency, so the "Testing {0}…" wrapper lives here instead.
            var progress = new Progress<string>(encoderLabel => StatusText = string.Format(Strings.Benchmark_TestingFormat, encoderLabel));
            var report = await _benchmarkService.RunAsync(progress);
            foreach (var result in report.Results)
                Results.Add(result);
            RecommendedConcurrency = report.RecommendedConcurrency;
            HasResults = true;
            StatusText = Strings.Benchmark_Done;
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusText = ex is FFmpegNotFoundException
                ? Strings.Benchmark_FFmpegNotFound
                : string.Format(Strings.Benchmark_FailedFormat, ex.Message);
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>The only values the "Concurrent conversions" segmented control in Settings
    /// actually offers. BenchmarkRecommendation.RecommendedConcurrency is a plain core-count
    /// calculation with no such ceiling — on hardware-accelerated 6+ core machines it can return
    /// 3, and on CPU-only machines with many cores (logicalProcessorCount / 4) it can return
    /// 5 or more. Applying that raw value left none of the three RadioButtons checked, which
    /// looked like "Apply" silently did nothing even though SimultaneousConversions genuinely
    /// changed underneath.</summary>
    private static readonly int[] SelectableConcurrencyValues = { 1, 2, 4 };

    [RelayCommand]
    private void ApplyRecommendation()
    {
        _settingsViewModel.SimultaneousConversions = SelectableConcurrencyValues
            .OrderBy(v => Math.Abs(v - RecommendedConcurrency))
            .First();
    }
}
