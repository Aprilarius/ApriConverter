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

public class MainViewModelTests : IDisposable
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-main-vm-{Guid.NewGuid()}.json");

    private MainViewModel MakeViewModel(out FakeThemeService themeService, out ISettingsStore settingsStore)
    {
        settingsStore = new JsonSettingsStore(_settingsFile);
        themeService = new FakeThemeService();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All);
        var queue = new QueueViewModel(new FakeMediaProbeForMainViewModelTests(), new FakeConversionEngineForMainViewModelTests(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FakeHardwareInfoProviderForMainViewModelTests());
        return new MainViewModel(queue, outputSettings, hardwareInfo, settingsStore, themeService);
    }

    [Fact]
    public void Constructor_LoadsThemeFromSettings()
    {
        var settingsStore = new JsonSettingsStore(_settingsFile);
        settingsStore.Save(new AppSettings { Theme = "Black" });

        var vm = MakeViewModel(out _, out _);

        vm.CurrentTheme.Should().Be("Black");
    }

    [Fact]
    public void SetTheme_AppliesAndPersistsNewTheme()
    {
        var vm = MakeViewModel(out var themeService, out var settingsStore);

        vm.SetThemeCommand.Execute("Light");

        vm.CurrentTheme.Should().Be("Light");
        themeService.LastAppliedTheme.Should().Be("Light");
        settingsStore.Load().Theme.Should().Be("Light");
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
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592);
}
