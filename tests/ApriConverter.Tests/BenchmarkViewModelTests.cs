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
        vm.StatusText.Should().Contain("Не удалось выполнить проверку");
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
        vm.StatusText.Should().Contain("FFmpeg не найден");
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
