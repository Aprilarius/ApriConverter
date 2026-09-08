using ApriConverter.App.Abstractions;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeThemeServiceForSettingsTests : IThemeService
{
    public void ApplyTheme(string themeName) { }
}

file sealed class ThrowingHardwareBenchmarkService : IHardwareBenchmarkService
{
    public Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in this test file");
}

file sealed class ThrowingThumbnailServiceForSettingsViewModelTests : IThumbnailService
{
    public Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in SettingsViewModel tests");
}

public class SettingsViewModelTests : IDisposable
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-settings-vm-{Guid.NewGuid()}.json");

    private (SettingsViewModel Settings, ISettingsStore Store) Make()
    {
        var store = new JsonSettingsStore(_settingsFile);
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), store);
        var queue = new QueueViewModel(new ThrowingMediaProbe(), new ThrowingConversionEngine(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FixedHardwareInfoProvider());
        var history = new HistoryViewModel();
        var compressionSettings = new CompressionSettingsViewModel(new HardwareCapabilities(), store);
        var compressQueue = new CompressQueueViewModel(new ThrowingMediaProbe(), new ThrowingConversionEngine(), compressionSettings);
        var mainViewModel = new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), new ThrowingThumbnailServiceForSettingsViewModelTests(), store, new FakeThemeServiceForSettingsTests(), compressionSettings, compressQueue);
        return (mainViewModel.Settings, store);
    }

    [Fact]
    public void Constructor_LoadsPerformanceFieldsFromStore()
    {
        var store = new JsonSettingsStore(_settingsFile);
        store.Save(new AppSettings { PreferredHardwareAccel = "Nvenc", MaxCpuThreads = 4, ProcessPriority = "High", MaxSimultaneousGpuJobs = 2 });

        var (settings, _) = Make();

        settings.PreferredHardwareAccel.Should().Be("Nvenc");
        settings.MaxCpuThreads.Should().Be(4);
        settings.ProcessPriority.Should().Be("High");
        settings.MaxSimultaneousGpuJobs.Should().Be(2);
    }

    [Fact]
    public void Save_PersistsPerformanceFields()
    {
        var (settings, store) = Make();
        settings.PreferredHardwareAccel = "QuickSync";
        settings.MaxCpuThreads = 8;
        settings.ProcessPriority = "BelowNormal";
        settings.MaxSimultaneousGpuJobs = 3;

        settings.SaveCommand.Execute(null);

        var loaded = store.Load();
        loaded.PreferredHardwareAccel.Should().Be("QuickSync");
        loaded.MaxCpuThreads.Should().Be(8);
        loaded.ProcessPriority.Should().Be("BelowNormal");
        loaded.MaxSimultaneousGpuJobs.Should().Be(3);
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}

file sealed class ThrowingMediaProbe : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in SettingsViewModel tests");
}

file sealed class ThrowingConversionEngine : IConversionEngine
{
    public Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Not exercised in SettingsViewModel tests");
}

file sealed class FixedHardwareInfoProvider : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592, 8);
}
