using ApriConverter.App.Abstractions;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

internal sealed class FakeThemeServiceForSettingsTests : IThemeService
{
    public List<string> AppliedThemes { get; } = new();
    public void ApplyTheme(string themeName) => AppliedThemes.Add(themeName);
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

    private (SettingsViewModel Settings, ISettingsStore Store, FakeThemeServiceForSettingsTests Theme) Make()
    {
        var store = new JsonSettingsStore(_settingsFile);
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), store);
        var queue = new QueueViewModel(new ThrowingMediaProbe(), new ThrowingConversionEngine(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FixedHardwareInfoProvider());
        var history = new HistoryViewModel();
        var compressionSettings = new CompressionSettingsViewModel(new HardwareCapabilities(), store);
        var compressQueue = new CompressQueueViewModel(new ThrowingMediaProbe(), new ThrowingConversionEngine(), compressionSettings);
        var theme = new FakeThemeServiceForSettingsTests();
        var download = new DownloadQueueViewModel(new FakeYtDlpService());
        var upscale = new UpscaleQueueViewModel(new FakeVideo2xService(), new Video2xCapabilities());
        var mainViewModel = new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), new ThrowingThumbnailServiceForSettingsViewModelTests(), store, theme, compressionSettings, compressQueue, download, upscale);
        return (mainViewModel.Settings, store, theme);
    }

    [Fact]
    public void Constructor_LoadsPerformanceFieldsFromStore()
    {
        var store = new JsonSettingsStore(_settingsFile);
        store.Save(new AppSettings { PreferredHardwareAccel = "Nvenc", MaxCpuThreads = 4, ProcessPriority = "High", MaxSimultaneousGpuJobs = 2 });

        var (settings, _, _) = Make();

        settings.PreferredHardwareAccel.Should().Be("Nvenc");
        settings.MaxCpuThreads.Should().Be(4);
        settings.ProcessPriority.Should().Be("High");
        settings.MaxSimultaneousGpuJobs.Should().Be(2);
    }

    [Fact]
    public void Save_PersistsPerformanceFields()
    {
        var (settings, store, _) = Make();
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

    [Fact]
    public void Constructor_UnknownPersistedTheme_NormalizesToLight()
    {
        var store = new JsonSettingsStore(_settingsFile);
        store.Save(new AppSettings { Theme = "Black" });

        var (settings, _, theme) = Make();

        settings.Appearance.Should().Be("Light");
        // Normalizing on load must not itself count as a live theme-apply.
        theme.AppliedThemes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("System")]
    public void Constructor_KnownPersistedTheme_LoadsAsIs(string persisted)
    {
        var store = new JsonSettingsStore(_settingsFile);
        store.Save(new AppSettings { Theme = persisted });

        var (settings, _, _) = Make();

        settings.Appearance.Should().Be(persisted);
    }

    [Fact]
    public void ChangingAppearance_AppliesThemeImmediately_WithoutRequiringSave()
    {
        var (settings, store, theme) = Make();
        theme.AppliedThemes.Clear();

        settings.Appearance = "Dark";

        theme.AppliedThemes.Should().ContainSingle().Which.Should().Be("Dark");
        // Live-apply is a preview — it must not silently persist ahead of Save().
        store.Load().Theme.Should().NotBe("Dark");
    }

    [Fact]
    public void Save_PersistsTheAlreadyLiveAppliedTheme()
    {
        var (settings, store, _) = Make();
        settings.Appearance = "Dark";

        settings.SaveCommand.Execute(null);

        store.Load().Theme.Should().Be("Dark");
    }

    [Fact]
    public async Task Save_UpdatesDownloadQueueConcurrency()
    {
        // Regression test: Save() previously called Configure on Queue/CompressQueue but never on
        // Download — the Download queue's concurrency limit stayed stuck at whatever it was set to
        // at app startup (App.xaml.cs, once) no matter how many times "Simultaneous conversions"
        // was changed and saved afterward.
        var store = new JsonSettingsStore(_settingsFile);
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), store);
        var queue = new QueueViewModel(new ThrowingMediaProbe(), new ThrowingConversionEngine(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FixedHardwareInfoProvider());
        var history = new HistoryViewModel();
        var compressionSettings = new CompressionSettingsViewModel(new HardwareCapabilities(), store);
        var compressQueue = new CompressQueueViewModel(new ThrowingMediaProbe(), new ThrowingConversionEngine(), compressionSettings);
        var theme = new FakeThemeServiceForSettingsTests();
        var ytDlp = new ControllableYtDlpService { BlockDownloadUntil = new TaskCompletionSource<bool>() };
        var download = new DownloadQueueViewModel(ytDlp);
        download.Configure(1); // starting limit, same as App.xaml.cs's real startup call
        var upscale = new UpscaleQueueViewModel(new FakeVideo2xService(), new Video2xCapabilities());
        var mainViewModel = new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history,
            new ThrowingHardwareBenchmarkService(), new ThrowingThumbnailServiceForSettingsViewModelTests(), store, theme, compressionSettings, compressQueue, download, upscale);
        download.OutputFolder = Path.GetTempPath();

        mainViewModel.Settings.SimultaneousConversions = 3;
        mainViewModel.Settings.SaveCommand.Execute(null);

        await download.AddUrlAsync("https://www.youtube.com/watch?v=1");
        await download.AddUrlAsync("https://www.youtube.com/watch?v=2");
        await download.AddUrlAsync("https://www.youtube.com/watch?v=3");
        await download.StartQueueCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => download.Items.Count(i => i.Status == JobStatus.Running) == 3);

        download.Items.Count(i => i.Status == JobStatus.Running).Should().Be(3);

        ytDlp.BlockDownloadUntil!.TrySetResult(true); // release the blocked downloads for cleanliness
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        condition().Should().BeTrue("condition should become true within the timeout");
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
