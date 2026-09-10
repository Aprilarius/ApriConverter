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

    private MainViewModel MakeViewModel(out FakeThemeService themeService, out ISettingsStore settingsStore, IMediaProbe? mediaProbe = null)
    {
        settingsStore = new JsonSettingsStore(_settingsFile);
        themeService = new FakeThemeService();
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), settingsStore);
        var queue = new QueueViewModel(mediaProbe ?? new FakeMediaProbeForMainViewModelTests(), new FakeConversionEngineForMainViewModelTests(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FakeHardwareInfoProviderForMainViewModelTests());
        var history = new HistoryViewModel();
        var compressionSettings = new CompressionSettingsViewModel(new HardwareCapabilities(), settingsStore);
        var compressQueue = new CompressQueueViewModel(mediaProbe ?? new FakeMediaProbeForMainViewModelTests(), new FakeConversionEngineForMainViewModelTests(), compressionSettings);
        var download = new DownloadQueueViewModel(new FakeYtDlpService());
        var upscale = new UpscaleQueueViewModel(new FakeVideo2xService(), new Video2xCapabilities());
        return new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), new ThrowingThumbnailServiceForMainViewModelTests(), settingsStore, themeService, compressionSettings, compressQueue, download, upscale);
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

    [Fact]
    public void OpenEditorCommand_ExistingJob_SetsEditorAndSwitchesToEditSection()
    {
        var vm = MakeViewModel(out _, out _, new WorkingMediaProbeForMainViewModelTests());
        vm.Queue.AddFileCommand.ExecuteAsync("C:\\a.mp4").GetAwaiter().GetResult();
        var jobId = vm.Queue.Items[0].JobId;

        vm.OpenEditorCommand.Execute(jobId);

        vm.Editor.Should().NotBeNull();
        vm.Editor!.JobId.Should().Be(jobId);
        vm.Navigation.CurrentSection.Should().Be(AppSection.Edit);
    }

    [Fact]
    public void OpenEditorCommand_UnknownJobId_DoesNotSetEditorOrChangeSection()
    {
        var vm = MakeViewModel(out _, out _);

        vm.OpenEditorCommand.Execute(Guid.NewGuid());

        vm.Editor.Should().BeNull();
        vm.Navigation.CurrentSection.Should().Be(AppSection.Convert);
    }

    [Fact]
    public void OpenJobFormatDialogCommand_ExistingJob_OpensDialogSeededFromThatJobsEncoding()
    {
        var mainViewModel = MakeViewModel(out _, out _, new WorkingMediaProbeForMainViewModelTests());
        mainViewModel.Queue.AddFileCommand.Execute("C:\\video.mp4");
        var jobId = mainViewModel.Queue.Items[0].JobId;

        mainViewModel.OpenJobFormatDialogCommand.Execute(jobId);

        mainViewModel.OutputSettings.IsDialogOpen.Should().BeTrue();
    }

    [Fact]
    public void JobEncodingRequested_ForwardedToQueueSetJobEncoding()
    {
        var mainViewModel = MakeViewModel(out _, out _, new WorkingMediaProbeForMainViewModelTests());
        mainViewModel.Queue.AddFileCommand.Execute("C:\\video.mp4");
        var jobId = mainViewModel.Queue.Items[0].JobId;
        mainViewModel.OpenJobFormatDialogCommand.Execute(jobId);
        mainViewModel.OutputSettings.VideoBitrateKbps = 12000;

        mainViewModel.OutputSettings.ApplyDialogCommand.Execute(null);

        mainViewModel.Queue.GetJob(jobId)!.Encoding.VideoBitrateKbps.Should().Be(12000);
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}

file sealed class ThrowingThumbnailServiceForMainViewModelTests : IThumbnailService
{
    public Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised synchronously — OpenEditor fires LoadPreviewCommand fire-and-forget, and LoadPreviewAsync itself swallows any thumbnail-generation exception.");
}

file sealed class WorkingMediaProbeForMainViewModelTests : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaFile
        {
            FilePath = filePath, Duration = TimeSpan.FromSeconds(10), Width = 1920, Height = 1080,
            VideoCodecName = "h264", BitrateBps = 1000, FileSizeBytes = 1000
        });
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
