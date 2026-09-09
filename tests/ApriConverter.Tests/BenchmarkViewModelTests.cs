using ApriConverter.App.Resources;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class ThrowingBenchmarkService : IHardwareBenchmarkService
{
    public Exception ExceptionToThrow { get; set; } = new InvalidOperationException("boom");
    public Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default) =>
        throw ExceptionToThrow;
}

file sealed class FixedRecommendationBenchmarkService : IHardwareBenchmarkService
{
    public int Recommendation { get; set; }
    public Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BenchmarkReport(new List<BenchmarkResult>(), Recommendation));
}

public class BenchmarkViewModelTests : IDisposable
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-benchmarkvm-{Guid.NewGuid()}.json");

    [Fact]
    public async Task RunAsync_ServiceThrows_ShowStatusStaysTrueAfterFailure()
    {
        var settingsStore = new JsonSettingsStore(_settingsFile);
        // BenchmarkViewModel.RunAsync's error path never touches the MainViewModel back-reference,
        // so a null! is safe here — mirrors the constructor shape used by MainViewModel.Settings.
        var settingsViewModel = new SettingsViewModel(settingsStore, null!);
        var vm = new BenchmarkViewModel(new ThrowingBenchmarkService(), settingsViewModel);

        await vm.RunCommand.ExecuteAsync(null);

        vm.IsRunning.Should().BeFalse();
        vm.HasError.Should().BeTrue();
        vm.ShowStatus.Should().BeTrue("the error message must remain visible after the run finishes");
        vm.StatusText.Should().Be(string.Format(Strings.Benchmark_FailedFormat, "boom"));
    }

    [Fact]
    public async Task RunAsync_FFmpegNotFound_ShowsFriendlyMessage()
    {
        var settingsStore = new JsonSettingsStore(_settingsFile);
        var settingsViewModel = new SettingsViewModel(settingsStore, null!);
        var service = new ThrowingBenchmarkService { ExceptionToThrow = new FFmpegNotFoundException() };
        var vm = new BenchmarkViewModel(service, settingsViewModel);

        await vm.RunCommand.ExecuteAsync(null);

        vm.HasError.Should().BeTrue();
        vm.ShowStatus.Should().BeTrue();
        vm.StatusText.Should().Be(Strings.Benchmark_FFmpegNotFound);
    }

    [Theory]
    [InlineData(3, 2)]  // BenchmarkRecommendation can return 3 on a 6-8 core hardware-accelerated
                        // machine — not one of the three selectable values; equidistant between
                        // 2 and 4, ties break toward the lower (safer, less resource-hungry) one
    [InlineData(5, 4)]  // a many-core CPU-only machine (logicalProcessorCount / 4) can return 5+
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 4)]
    public async Task ApplyRecommendation_SnapsToTheNearestSelectableConcurrencyValue(int recommended, int expected)
    {
        // Settings' "Concurrent conversions" control only offers 1/2/4 — applying a raw
        // recommendation of (say) 3 left none of those three RadioButtons checked, which looked
        // like "Apply" had silently done nothing even though SimultaneousConversions had in fact
        // changed underneath, just to a value the UI can't represent.
        var settingsStore = new JsonSettingsStore(_settingsFile);
        var settingsViewModel = new SettingsViewModel(settingsStore, null!);
        var vm = new BenchmarkViewModel(new FixedRecommendationBenchmarkService { Recommendation = recommended }, settingsViewModel);
        await vm.RunCommand.ExecuteAsync(null);

        vm.ApplyRecommendationCommand.Execute(null);

        settingsViewModel.SimultaneousConversions.Should().Be(expected);
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
