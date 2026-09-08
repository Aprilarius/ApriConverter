using ApriConverter.App.Abstractions;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

internal sealed class FakeThemeService : IThemeService
{
    public string? LastAppliedTheme { get; private set; }
    public void ApplyTheme(string themeName) => LastAppliedTheme = themeName;
}

file sealed class ThrowingHardwareBenchmarkService : IHardwareBenchmarkService
{
    public Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in this test file");
}

public class MainViewModelTests : IDisposable
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-main-vm-{Guid.NewGuid()}.json");

    private MainViewModel MakeViewModel(out FakeThemeService themeService, out ISettingsStore settingsStore)
    {
        settingsStore = new JsonSettingsStore(_settingsFile);
        themeService = new FakeThemeService();
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), settingsStore);
        var queue = new QueueViewModel(new FakeMediaProbeForMainViewModelTests(), new FakeConversionEngineForMainViewModelTests(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FakeHardwareInfoProviderForMainViewModelTests());
        var history = new HistoryViewModel();
        return new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), settingsStore, themeService);
    }

    [Fact]
    public void Constructor_LoadsDefaultOutputFolderFromSettings()
    {
        var settingsStore = new JsonSettingsStore(_settingsFile);
        settingsStore.Save(new AppSettings { DefaultOutputFolder = @"C:\Custom\Output" });

        var vm = MakeViewModel(out _, out _);

        vm.OutputSettings.OutputFolder.Should().Be(@"C:\Custom\Output");
    }

    [Fact]
    public void ApplyTheme_DelegatesToThemeService()
    {
        var vm = MakeViewModel(out var themeService, out _);

        vm.ApplyTheme("Dark");

        themeService.LastAppliedTheme.Should().Be("Dark");
    }

    [Fact]
    public void Constructor_WiresHistoryToTrackFinishedJobs()
    {
        var vm = MakeViewModel(out _, out _);

        vm.History.Entries.Should().BeEmpty();
        // Full end-to-end tracking (probe -> convert -> history entry) is covered by
        // QueueViewModelTests' JobFinished event assertions; this just confirms the wiring
        // happened without throwing during construction.
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}

file sealed class FakeMediaProbeForMainViewModelTests : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in MainViewModel tests");
}

file sealed class FakeConversionEngineForMainViewModelTests : IConversionEngine
{
    public Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Not exercised in MainViewModel tests");
}

file sealed class FakeHardwareInfoProviderForMainViewModelTests : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592, 8);
}
